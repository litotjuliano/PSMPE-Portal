using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.Infrastructure.Services;

/// <summary>Creates dormant legacy accounts from the clean workbook. One transaction per row (when
/// the provider is relational), so one bad row never blocks the rest. Safe to rerun: a row whose
/// MembershipNo already exists is skipped.</summary>
public class LegacyImportService(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    IFileStorageService storage,
    IAuditLogService auditLog,
    ILogger<LegacyImportService> logger) : ILegacyImportService
{
    public const string PlaceholderDomain = "invalid.local";

    public static string PlaceholderEmail(string membershipNo) => $"legacy-{membershipNo.ToLowerInvariant()}@{PlaceholderDomain}";

    public async Task<IReadOnlyList<LegacyImportOutcome>> ImportAsync(
        IReadOnlyList<LegacyMemberRow> rows, IReadOnlyDictionary<string, string> chapterMap,
        LegacyImportOptions options, CancellationToken cancellationToken = default)
    {
        var problems = LegacyRowValidator.Validate(rows);
        var chapters = await db.Chapters.AsNoTracking().ToListAsync(cancellationToken);
        var outcomes = new List<LegacyImportOutcome>(rows.Count);

        for (var i = 0; i < rows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[i];
            LegacyImportOutcome Outcome(LegacyImportResult result, string? detail) => new(row.MembershipNo, row.SourceRef, result, detail);

            if (problems[i].Count > 0) { outcomes.Add(Outcome(LegacyImportResult.Skipped, string.Join(",", problems[i]))); continue; }
            if (!row.Keep) { outcomes.Add(Outcome(LegacyImportResult.Skipped, "NOT_KEPT")); continue; }

            var membershipNo = row.MembershipNo.ToUpperInvariant();
            var lowerNo = membershipNo.ToLowerInvariant();
            if (await db.Members.AnyAsync(m => m.MembershipNo != null && m.MembershipNo.ToLower() == lowerNo, cancellationToken))
            {
                outcomes.Add(Outcome(LegacyImportResult.Skipped, "ALREADY_IMPORTED"));
                continue;
            }

            var email = ResolveEmail(row, membershipNo, options.MaskEmailsInbox);
            if (await userManager.FindByEmailAsync(email) is not null)
            {
                outcomes.Add(Outcome(LegacyImportResult.Skipped, "EXISTS_IN_PORTAL"));
                continue;
            }

            if (options.DryRun)
            {
                var dryPhoto = FirstPhotoName(row.Photo);
                outcomes.Add(dryPhoto != "" && !File.Exists(Path.Combine(options.PhotoDirectory ?? "", dryPhoto))
                    ? Outcome(LegacyImportResult.Failed, $"Photo file not found: {dryPhoto}")
                    : Outcome(LegacyImportResult.WouldCreate, null));
                continue;
            }

            try
            {
                var chapterId = ResolveChapterId(row.ChapterRaw, chapterMap, chapters);
                await CreateAsync(row, membershipNo, email, chapterId, options, cancellationToken);
                outcomes.Add(Outcome(LegacyImportResult.Created, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Legacy import failed for {MembershipNo}", membershipNo);
                db.ChangeTracker.Clear();
                outcomes.Add(Outcome(LegacyImportResult.Failed, ex.Message));
            }
            finally
            {
                // A failed (swallowed) audit write must not leave an Added AuditLog for the next row's SaveChanges.
                db.ChangeTracker.Clear();
            }
        }

        return outcomes;
    }

    private async Task CreateAsync(LegacyMemberRow row, string membershipNo, string email, Guid? chapterId,
        LegacyImportOptions options, CancellationToken cancellationToken)
    {
        // Resolve the photo first: a missing file fails the row before anything is written.
        string? photoPath = null;
        var photoName = FirstPhotoName(row.Photo);
        if (photoName != "")
        {
            photoPath = Path.Combine(options.PhotoDirectory ?? "", photoName);
            if (!File.Exists(photoPath)) throw new FileNotFoundException($"Photo file not found: {photoName}");
        }

        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        string? savedKey = null;
        try
        {
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                DisplayName = $"{row.FirstName} {row.LastName}".Trim(),
                EmailConfirmed = false,
                IsLegacyImport = true,
                LegacyImportBatch = options.Batch,
            };
            ThrowIfFailed(await userManager.CreateAsync(user));
            ThrowIfFailed(await userManager.AddToRoleAsync(user, RoleNames.Member));

            var member = LegacyMemberMapper.ToMember(row, user.Id, chapterId, DateTimeOffset.UtcNow);
            db.Members.Add(member);

            if (photoPath is not null)
            {
                var ext = Path.GetExtension(photoPath).ToLowerInvariant();
                savedKey = $"{user.Id}/legacy-photo{ext}";
                await using var file = File.OpenRead(photoPath);
                await storage.SaveAsync(savedKey, file, cancellationToken);
                db.MemberUploads.Add(new MemberUpload
                {
                    UserId = user.Id,
                    Kind = UploadKind.Photo,
                    StorageKey = savedKey,
                    ContentType = ext == ".png" ? "image/png" : "image/jpeg",
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            await auditLog.RecordAsync("legacy.import", actorUserId: null, actorIp: null, "Member", member.Id,
                JsonSerializer.Serialize(new { membershipNo, batch = options.Batch, source = row.SourceRef }), cancellationToken);
        }
        catch
        {
            if (savedKey is not null) await storage.DeleteAsync(savedKey, CancellationToken.None);
            throw;
        }
    }

    public async Task<LegacyRollbackSummary> RollbackAsync(string batch, CancellationToken cancellationToken = default)
    {
        var userIds = await db.Users.AsNoTracking()
            .Where(u => u.IsLegacyImport && u.LegacyImportBatch == batch && u.LegacyClaimedAt == null)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        int removed = 0, kept = 0;
        foreach (var userId in userIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await RemoveUserAsync(userId, batch, cancellationToken)) removed++; else kept++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Rollback failed for user {UserId}; keeping it", userId);
                db.ChangeTracker.Clear();
                kept++;
            }
        }

        return new LegacyRollbackSummary(removed, kept);
    }

    /// <summary>Returns true if removed, false if kept (activity on record, or the user could not be deleted).</summary>
    private async Task<bool> RemoveUserAsync(Guid userId, string batch, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return false;

        var member = await db.Members.FirstOrDefaultAsync(m => m.UserId == userId, cancellationToken);
        if (member is not null
            && (await db.Payments.AnyAsync(p => p.MemberId == member.Id, cancellationToken)
                || await db.EventRegistrations.AnyAsync(r => r.MemberId == member.Id, cancellationToken)
                || await db.PrcVerificationHistories.AnyAsync(h => h.MemberId == member.Id, cancellationToken)))
        {
            return false;
        }

        var uploads = await db.MemberUploads.Where(u => u.UserId == userId).ToListAsync(cancellationToken);
        var keys = uploads.Select(u => u.StorageKey).ToList();
        db.MemberUploads.RemoveRange(uploads);
        if (member is not null) db.Members.Remove(member);
        await db.SaveChangesAsync(cancellationToken);

        // Files go only after the rows are saved, so a failed save never leaves rows pointing at deleted files.
        foreach (var key in keys) await storage.DeleteAsync(key, cancellationToken);

        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            logger.LogError("Rollback could not delete user {UserId}: {Errors}", userId, string.Join("; ", result.Errors.Select(e => e.Description)));
            return false;
        }

        await auditLog.RecordAsync("legacy.rollback", null, null, "User", userId,
            JsonSerializer.Serialize(new { batch, membershipNo = member?.MembershipNo }), cancellationToken);
        db.ChangeTracker.Clear();
        return true;
    }

    // The Photo cell may rarely hold several filenames separated by "; " - only the first is used.
    private static string FirstPhotoName(string photo) =>
        Path.GetFileName(photo.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p != "") ?? ""); // GetFileName: a cell like "../x.jpg" cannot leave the photo folder

    private static string ResolveEmail(LegacyMemberRow row, string membershipNo, string? maskInbox)
    {
        if (row.Email == "") return PlaceholderEmail(membershipNo);
        if (string.IsNullOrWhiteSpace(maskInbox)) return row.Email.ToLowerInvariant();
        var at = maskInbox.IndexOf('@');
        return $"{maskInbox[..at]}+{membershipNo.ToLowerInvariant()}{maskInbox[at..]}".ToLowerInvariant();
    }

    private static Guid? ResolveChapterId(string chapterRaw, IReadOnlyDictionary<string, string> chapterMap, IReadOnlyList<Chapter> chapters)
    {
        if (chapterRaw == "" || !chapterMap.TryGetValue(chapterRaw.Trim().ToUpperInvariant(), out var portalName)) return null;
        return chapters.FirstOrDefault(c => string.Equals(c.Name, portalName.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
