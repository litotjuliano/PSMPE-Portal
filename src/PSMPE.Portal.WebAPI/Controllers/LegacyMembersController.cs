using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Authorization;
using PSMPE.Portal.WebAPI.Services;

namespace PSMPE.Portal.WebAPI.Controllers;

/// <summary>
/// Staff actions for imported legacy members, keyed by Member id: view the legacy details, send a
/// claim link (optionally to a corrected email), or activate the account for a member who can't do
/// it themselves (temporary password + forced change). Identity is checked by staff offline.
/// </summary>
[ApiController]
[Authorize]
[Route("api/admin/legacy-members")]
public class LegacyMembersController(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    LegacyClaimLinkSender linkSender,
    IAuditLogService auditLog,
    IWebHostEnvironment env) : ControllerBase
{
    private bool ShowDevLinks => !env.IsProduction();

    private Guid? CallerId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    [HttpGet("{memberId:guid}")]
    [RequirePermission(Permissions.Members.View)]
    public async Task<ActionResult<LegacyAccountDto>> Get(Guid memberId, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, cancellationToken);
        var user = member is null ? null : await userManager.FindByIdAsync(member.UserId.ToString());
        if (member is null || user is null)
        {
            return NotFound();
        }

        return Ok(new LegacyAccountDto(
            user.IsLegacyImport, user.LegacyClaimedAt is not null, user.LegacyClaimedAt, user.Email ?? "",
            LegacyAccount.IsPlaceholderEmail(user.Email), member.LegacyFullName, member.LegacyMemberClass,
            member.LegacyNotes, user.LegacyImportBatch, member.Status.ToString()));
    }

    [HttpPost("{memberId:guid}/claim-link")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<SendLegacyClaimLinkResponse>> SendClaimLink(
        Guid memberId, SendLegacyClaimLinkRequest request, CancellationToken cancellationToken)
    {
        var (member, user, error) = await LoadUnclaimedAsync(memberId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var newEmail = request.Email?.Trim();
        var previousEmail = user!.Email;
        if (!string.IsNullOrEmpty(newEmail))
        {
            var changeError = await ChangeEmailAsync(user!, newEmail);
            if (changeError is not null)
            {
                return changeError;
            }
        }
        else if (LegacyAccount.IsPlaceholderEmail(user!.Email))
        {
            return BadRequest(new { message = "This member has no email on file. Enter their current email address.", code = "EMAIL_REQUIRED" });
        }

        var (sent, link) = await linkSender.SendAsync(user!, cancellationToken);
        if (!sent)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "The email could not be sent right now. Please try again in a few minutes." });
        }

        await auditLog.RecordAsync("legacy.claim_link_sent", CallerId, actorIp: null, "Member", member!.Id,
            JsonSerializer.Serialize(EmailAudit(new Dictionary<string, object?> { ["by"] = "admin" }, previousEmail, user!.Email)), cancellationToken);
        return Ok(new SendLegacyClaimLinkResponse(user!.Email!, ShowDevLinks ? link : null));
    }

    [HttpPost("{memberId:guid}/assisted-activation")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<AssistedActivationResponse>> AssistedActivation(
        Guid memberId, AssistedActivationRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? "";
        if (email == "" || LegacyAccount.IsPlaceholderEmail(email))
        {
            return BadRequest(new { message = "Enter the email address the member will sign in with.", code = "EMAIL_REQUIRED" });
        }

        if (!LegacyAccount.IdentityChecks.Contains(request.IdentityCheck))
        {
            return BadRequest(new { message = "Choose how you confirmed the member's identity.", code = "IDENTITY_CHECK_REQUIRED" });
        }

        var (member, user, error) = await LoadUnclaimedAsync(memberId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var previousEmail = user!.Email;
        var changeError = await ChangeEmailAsync(user!, email);
        if (changeError is not null)
        {
            return changeError;
        }

        var temporaryPassword = TemporaryPasswordGenerator.Generate();

        // Set everything on the tracked user first: AddPasswordAsync validates the password and only
        // on success persists the user in a single update, so a failure saves none of these fields.
        // (The email change above is a separate, valid write and stays.)
        var now = DateTimeOffset.UtcNow;
        user!.EmailConfirmed = true;
        user.MustChangePassword = true;
        // Consent given verbally to staff; who recorded it and how identity was checked go to the audit log.
        user.DataPrivacyConsentAt = now;
        user.DataPrivacyConsentVersion = DataPrivacyConsent.CurrentVersion;
        user.LegacyClaimedAt = now;
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var added = await userManager.AddPasswordAsync(user, temporaryPassword);
        if (!added.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(added.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        await auditLog.RecordAsync("legacy.assisted_activation", CallerId, actorIp: null, "Member", member!.Id,
            JsonSerializer.Serialize(EmailAudit(
                new Dictionary<string, object?> { ["identityCheck"] = request.IdentityCheck, ["consent"] = "verbal", ["recordedBy"] = CallerId },
                previousEmail, user.Email)), cancellationToken);
        return Ok(new AssistedActivationResponse(user.Email!, temporaryPassword));
    }

    private async Task<(Member? Member, ApplicationUser? User, ActionResult? Error)> LoadUnclaimedAsync(Guid memberId, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, cancellationToken);
        var user = member is null ? null : await userManager.FindByIdAsync(member.UserId.ToString());
        if (member is null || user is null)
        {
            return (null, null, NotFound());
        }

        if (!user.IsLegacyImport)
        {
            return (null, null, BadRequest(new { message = "This member is not an imported legacy record.", code = "NOT_LEGACY" }));
        }

        if (user.LegacyClaimedAt is not null)
        {
            return (null, null, Conflict(new { message = "This record has already been activated.", code = "LEGACY_ALREADY_CLAIMED" }));
        }

        if (member.Status == MembershipStatus.Deactivated)
        {
            return (null, null, BadRequest(new { message = "This record is deactivated (deceased) and cannot be activated.", code = "LEGACY_DEACTIVATED" }));
        }

        return (member, user, null);
    }

    /// <summary>Adds emailChanged (and previous/new email, only when it really changed) to audit metadata.</summary>
    private static Dictionary<string, object?> EmailAudit(Dictionary<string, object?> metadata, string? previousEmail, string? currentEmail)
    {
        var changed = !string.Equals(previousEmail, currentEmail, StringComparison.OrdinalIgnoreCase);
        metadata["emailChanged"] = changed;
        if (changed)
        {
            metadata["previousEmail"] = previousEmail;
            metadata["newEmail"] = currentEmail;
        }

        return metadata;
    }

    /// <returns>null on success, otherwise the error response.</returns>
    private async Task<ActionResult?> ChangeEmailAsync(ApplicationUser user, string email)
    {
        email = email.ToLowerInvariant();
        if (string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!LegacyRowValidator.IsValidEmail(email))
        {
            return BadRequest(new { message = "Enter a valid email address.", code = "EMAIL_INVALID" });
        }

        var existing = await userManager.FindByEmailAsync(email) ?? await userManager.FindByNameAsync(email);
        if (existing is not null && existing.Id != user.Id)
        {
            return Conflict(new { message = "Another portal account already uses this email.", code = "EMAIL_IN_USE" });
        }

        var result = await userManager.SetEmailAsync(user, email);
        if (result.Succeeded)
        {
            result = await userManager.SetUserNameAsync(user, email);
        }

        return result.Succeeded
            ? null
            : ValidationProblem(new ValidationProblemDetails(result.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
    }
}
