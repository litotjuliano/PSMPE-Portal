using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyImportServiceTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly string _photoDir = Directory.CreateTempSubdirectory("legacy-photos-").FullName;

    public LegacyImportServiceTests(CustomWebApplicationFactory factory) => _factory = factory;

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync()
    {
        Directory.Delete(_photoDir, recursive: true);
        return Task.CompletedTask;
    }

    // Unique per test run within this class's shared database (random numbers could collide).
    private static int _nextNo = 5000;
    private static string NewNo() => "PE" + Interlocked.Increment(ref _nextNo);

    private static LegacyMemberRow Row(string no, string email = "", string photo = "", string chapterRaw = "", bool keep = true,
        string first = "Juan", bool deceased = false) => new()
    {
        MembershipNo = no, FullNameAsListed = $"SANTOS, {first.ToUpperInvariant()} P.", LastName = "Santos", FirstName = first,
        MiddleInitial = "P.", Email = email, EmailAsListed = email, Photo = photo, ChapterRaw = chapterRaw,
        Keep = keep, Deceased = deceased, SourceSheet = "main", SourceRow = 1,
    };

    private async Task<IReadOnlyList<LegacyImportOutcome>> ImportAsync(LegacyImportOptions options,
        IReadOnlyDictionary<string, string>? chapters = null, params LegacyMemberRow[] rows)
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ILegacyImportService>();
        return await svc.ImportAsync(rows, chapters ?? new Dictionary<string, string>(), options);
    }

    private static LegacyImportOptions Opts(bool dryRun = false, string? photos = null, string? mask = null) =>
        new("test-batch", dryRun, photos, mask);

    [Fact]
    public async Task CreatesDormantLegacyUserAndMember()
    {
        var no = NewNo();
        var email = $"{Guid.NewGuid()}@example.com";

        var outcomes = await ImportAsync(Opts(), null, Row(no, email));

        Assert.Equal(LegacyImportResult.Created, Assert.Single(outcomes).Result);
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True(user!.IsLegacyImport);
        Assert.Equal("test-batch", user.LegacyImportBatch);
        Assert.Null(user.LegacyClaimedAt);
        Assert.False(user.EmailConfirmed);
        Assert.False(await users.HasPasswordAsync(user));
        Assert.True(await users.IsInRoleAsync(user, RoleNames.Member));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var member = await db.Members.SingleAsync(m => m.UserId == user.Id);
        Assert.Equal(no, member.MembershipNo);
        Assert.Equal(MembershipStatus.Expired, member.Status);
        Assert.NotNull(member.ApprovedAt);
        Assert.NotNull(member.SubmittedAt);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EventType == "legacy.import" && a.TargetId == member.Id));
    }

    [Fact]
    public async Task NoEmail_UsesPlaceholder()
    {
        var no = NewNo();
        await ImportAsync(Opts(), null, Row(no));

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.NotNull(await users.FindByEmailAsync($"legacy-{no.ToLowerInvariant()}@invalid.local"));
    }

    [Fact]
    public async Task SecondRun_SkipsAlreadyImported()
    {
        var row = Row(NewNo(), $"{Guid.NewGuid()}@example.com");
        await ImportAsync(Opts(), null, row);

        var second = await ImportAsync(Opts(), null, row);

        var outcome = Assert.Single(second);
        Assert.Equal(LegacyImportResult.Skipped, outcome.Result);
        Assert.Equal("ALREADY_IMPORTED", outcome.Detail);
    }

    [Fact]
    public async Task EmailAlreadyUsedByAnotherAccount_IsSkipped()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.CreateAsync(new ApplicationUser { UserName = email, Email = email, DisplayName = "Existing" }, "Password123!");
        }

        var outcome = Assert.Single(await ImportAsync(Opts(), null, Row(NewNo(), email)));

        Assert.Equal(LegacyImportResult.Skipped, outcome.Result);
        Assert.Equal("EXISTS_IN_PORTAL", outcome.Detail);
    }

    [Fact]
    public async Task BlockedAndNotKeptRows_AreSkippedWithReason()
    {
        var outcomes = await ImportAsync(Opts(), null, Row(NewNo(), first: ""), Row(NewNo(), keep: false));

        Assert.Equal("NAME_CHECK", outcomes[0].Detail);
        Assert.Equal(LegacyImportResult.Skipped, outcomes[0].Result);
        Assert.Equal("NOT_KEPT", outcomes[1].Detail);
    }

    [Fact]
    public async Task DryRun_WritesNothing()
    {
        var no = NewNo();
        var outcome = Assert.Single(await ImportAsync(Opts(dryRun: true), null, Row(no, $"{Guid.NewGuid()}@example.com")));

        Assert.Equal(LegacyImportResult.WouldCreate, outcome.Result);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Members.AnyAsync(m => m.MembershipNo == no));
    }

    [Fact]
    public async Task MaskEmails_RewritesRealEmailsToTestInbox()
    {
        var no = NewNo();
        await ImportAsync(Opts(mask: "qa@example.com"), null, Row(no, "real.person@yahoo.com"));

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.NotNull(await users.FindByEmailAsync($"qa+{no.ToLowerInvariant()}@example.com"));
        Assert.Null(await users.FindByEmailAsync("real.person@yahoo.com"));
    }

    [Fact]
    public async Task ChapterAndPhoto_AreAttached()
    {
        var chapterName = $"Legacy Test {Guid.NewGuid():N}";
        Guid chapterId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var chapter = new Chapter { Name = chapterName };
            db.Chapters.Add(chapter);
            await db.SaveChangesAsync();
            chapterId = chapter.Id;
        }
        var photoBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };
        await File.WriteAllBytesAsync(Path.Combine(_photoDir, "p.jpg"), photoBytes);
        var no = NewNo();

        await ImportAsync(Opts(photos: _photoDir), new Dictionary<string, string> { ["NAGA"] = chapterName },
            Row(no, $"{Guid.NewGuid()}@example.com", photo: "p.jpg", chapterRaw: "Naga"));

        using var check = _factory.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var member = await checkDb.Members.SingleAsync(m => m.MembershipNo == no);
        Assert.Equal(chapterId, member.ChapterId);
        var upload = await checkDb.MemberUploads.SingleAsync(u => u.UserId == member.UserId && u.Kind == UploadKind.Photo);
        Assert.Equal("image/jpeg", upload.ContentType);
        await using var stored = await check.ServiceProvider.GetRequiredService<IFileStorageService>().OpenReadAsync(upload.StorageKey);
        Assert.NotNull(stored);
    }

    [Fact]
    public async Task MissingPhotoFile_FailsThatRowOnly()
    {
        var good = NewNo();
        var bad = NewNo();
        var outcomes = await ImportAsync(Opts(photos: _photoDir), null,
            Row(bad, $"{Guid.NewGuid()}@example.com", photo: "missing.jpg"),
            Row(good, $"{Guid.NewGuid()}@example.com"));

        Assert.Equal(LegacyImportResult.Failed, outcomes[0].Result);
        Assert.Contains("missing.jpg", outcomes[0].Detail);
        Assert.Equal(LegacyImportResult.Created, outcomes[1].Result);
    }

    [Fact]
    public async Task MultiplePhotoNames_UsesTheFirstOnly()
    {
        await File.WriteAllBytesAsync(Path.Combine(_photoDir, "first.jpg"), [0xFF, 0xD8, 0xFF, 0xE0, 1]);
        var no = NewNo();

        var outcome = Assert.Single(await ImportAsync(Opts(photos: _photoDir), null,
            Row(no, $"{Guid.NewGuid()}@example.com", photo: "first.jpg; second.jpg")));

        Assert.Equal(LegacyImportResult.Created, outcome.Result);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var member = await db.Members.SingleAsync(m => m.MembershipNo == no);
        Assert.Equal(1, await db.MemberUploads.CountAsync(u => u.UserId == member.UserId && u.Kind == UploadKind.Photo));
    }

    [Fact]
    public async Task Rollback_RemovesOnlyUnclaimedAccountsOfThatBatch()
    {
        var batch = $"rb-{Guid.NewGuid():N}";
        var unclaimed = NewNo();
        var claimed = NewNo();
        var otherBatch = NewNo();
        var withPayment = NewNo();
        await ImportAsync(new LegacyImportOptions(batch, false, null, null), null,
            Row(unclaimed, $"{Guid.NewGuid()}@example.com"), Row(claimed, $"{Guid.NewGuid()}@example.com"),
            Row(withPayment, $"{Guid.NewGuid()}@example.com"));
        await ImportAsync(new LegacyImportOptions("other-batch", false, null, null), null, Row(otherBatch, $"{Guid.NewGuid()}@example.com"));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var claimedMember = await db.Members.Include(m => m.User).SingleAsync(m => m.MembershipNo == claimed);
            claimedMember.User.LegacyClaimedAt = DateTimeOffset.UtcNow;
            var payer = await db.Members.SingleAsync(m => m.MembershipNo == withPayment);
            db.Payments.Add(new Payment { MemberId = payer.Id, Kind = PaymentKind.Renewal, Amount = 100, PaidOn = new DateOnly(2026, 11, 1) });
            await db.SaveChangesAsync();
        }

        LegacyRollbackSummary summary;
        using (var scope = _factory.Services.CreateScope())
        {
            summary = await scope.ServiceProvider.GetRequiredService<ILegacyImportService>().RollbackAsync(batch);
        }

        Assert.Equal(1, summary.Removed);
        Assert.Equal(1, summary.KeptBecauseOfActivity);
        using var check = _factory.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await checkDb.Members.AnyAsync(m => m.MembershipNo == unclaimed));
        Assert.True(await checkDb.Members.AnyAsync(m => m.MembershipNo == claimed));
        Assert.True(await checkDb.Members.AnyAsync(m => m.MembershipNo == withPayment));
        Assert.True(await checkDb.Members.AnyAsync(m => m.MembershipNo == otherBatch));
    }

    [Fact]
    public async Task DryRun_MissingPhoto_ReportsFailed()
    {
        var outcome = Assert.Single(await ImportAsync(Opts(dryRun: true, photos: _photoDir), null,
            Row(NewNo(), $"{Guid.NewGuid()}@example.com", photo: "nope.jpg; other.jpg")));

        Assert.Equal(LegacyImportResult.Failed, outcome.Result);
        Assert.Equal("Photo file not found: nope.jpg", outcome.Detail);
    }

    [Fact]
    public async Task Rollback_KeepsMemberWithPrcHistory_AndDeletesPhotoOfRemovedMember()
    {
        var batch = $"rb-{Guid.NewGuid():N}";
        await File.WriteAllBytesAsync(Path.Combine(_photoDir, "rb.jpg"), [0xFF, 0xD8, 0xFF, 0xE0, 1]);
        var withHistory = NewNo();
        var plain = NewNo();
        await ImportAsync(new LegacyImportOptions(batch, false, _photoDir, null), null,
            Row(withHistory, $"{Guid.NewGuid()}@example.com"), Row(plain, $"{Guid.NewGuid()}@example.com", photo: "rb.jpg"));

        Guid plainUserId;
        string photoKey;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var m = await db.Members.SingleAsync(x => x.MembershipNo == withHistory);
            db.PrcVerificationHistories.Add(new PrcVerificationHistory
            {
                MemberId = m.Id, Decision = PrcVerificationDecision.Approved, DecidedByUserId = Guid.NewGuid(),
            });
            await db.SaveChangesAsync();
            var p = await db.Members.SingleAsync(x => x.MembershipNo == plain);
            plainUserId = p.UserId;
            photoKey = (await db.MemberUploads.SingleAsync(u => u.UserId == plainUserId)).StorageKey;
        }

        LegacyRollbackSummary summary;
        using (var scope = _factory.Services.CreateScope())
        {
            summary = await scope.ServiceProvider.GetRequiredService<ILegacyImportService>().RollbackAsync(batch);
        }

        Assert.Equal(1, summary.Removed);
        Assert.Equal(1, summary.KeptBecauseOfActivity);
        using var check = _factory.Services.CreateScope();
        Assert.Null(await check.ServiceProvider.GetRequiredService<IFileStorageService>().OpenReadAsync(photoKey));
        Assert.True(await check.ServiceProvider.GetRequiredService<ApplicationDbContext>().Members.AnyAsync(m => m.MembershipNo == withHistory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhotoWithPathTraversal_DoesNotReadOutsideThePhotoDirectory(bool dryRun)
    {
        var photoDir = Directory.CreateDirectory(Path.Combine(_photoDir, "inner")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(_photoDir, "p.jpg"), [0xFF, 0xD8, 0xFF, 0xE0, 1]);

        var outcome = Assert.Single(await ImportAsync(Opts(dryRun: dryRun, photos: photoDir), null,
            Row(NewNo(), $"{Guid.NewGuid()}@example.com", photo: "../p.jpg")));

        Assert.Equal(LegacyImportResult.Failed, outcome.Result);
        Assert.Contains("p.jpg", outcome.Detail);
    }
}
