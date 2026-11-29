using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.Extensions;
using PSMPE.Portal.WebAPI.Services;

namespace PSMPE.Portal.WebAPI.Controllers;

/// <summary>
/// Self-service activation of an imported legacy membership record: request a link by email,
/// preview whose record it is, then set a password + give consent. Responses to the request step
/// never reveal whether a record exists.
/// </summary>
[ApiController]
[Route("api/auth/legacy-claim")]
public class LegacyClaimController(
    UserManager<ApplicationUser> userManager,
    IApplicationDbContext db,
    LegacyClaimLinkSender linkSender,
    AuthResponseFactory authResponses,
    IEmailSendThrottle emailSendThrottle,
    IAuditLogService auditLog,
    IWebHostEnvironment env) : ControllerBase
{
    private const string GenericMessage =
        "If a PSMPE membership record matches that email, we've sent a link to activate it. Please check your inbox and spam folder.";

    private const string InvalidLinkMessage =
        "This activation link is invalid or has expired. Request a new one from the \"Claim your membership\" page.";

    private bool ShowDevLinks => !env.IsProduction();

    [HttpPost]
    [EnableRateLimiting(RateLimitingServiceExtensions.AuthEmailSendPolicy)]
    public async Task<ActionResult<LegacyClaimRequestResponse>> RequestClaim(LegacyClaimRequest request, CancellationToken cancellationToken)
    {
        var user = string.IsNullOrWhiteSpace(request.Email) ? null : await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || LegacyAccount.IsPlaceholderEmail(user.Email) || await FindClaimableMemberAsync(user, cancellationToken) is null)
        {
            return Ok(new LegacyClaimRequestResponse(GenericMessage));
        }

        if (!emailSendThrottle.TryRecordSend(user.Email!))
        {
            await auditLog.RecordAsync("auth.email_throttle.blocked", user.Id, actorIp: null, targetType: null, targetId: null,
                JsonSerializer.Serialize(new { email = user.Email }), cancellationToken);
            return Ok(new LegacyClaimRequestResponse(GenericMessage));
        }

        var (sent, link) = await linkSender.SendAsync(user, cancellationToken);
        if (!sent)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "We couldn't send the email right now. Please try again in a few minutes." });
        }

        await auditLog.RecordAsync("legacy.claim_link_sent", user.Id, actorIp: null, "User", user.Id,
            JsonSerializer.Serialize(new { by = "self" }), cancellationToken);
        return Ok(new LegacyClaimRequestResponse(GenericMessage, ShowDevLinks ? link : null));
    }

    [HttpPost("preview")]
    [EnableRateLimiting(RateLimitingServiceExtensions.AuthIpPolicy)]
    public async Task<ActionResult<LegacyClaimPreviewResponse>> Preview(LegacyClaimPreviewRequest request, CancellationToken cancellationToken)
    {
        var (user, member) = await ResolveValidClaimAsync(request.UserId, request.Token, cancellationToken);
        if (user is null)
        {
            return BadRequest(new { message = InvalidLinkMessage });
        }

        return Ok(new LegacyClaimPreviewResponse(user.DisplayName, member!.MembershipNo, user.Email!));
    }

    [HttpPost("complete")]
    [EnableRateLimiting(RateLimitingServiceExtensions.AuthIpPolicy)]
    public async Task<ActionResult<AuthResponse>> Complete(CompleteLegacyClaimRequest request, CancellationToken cancellationToken)
    {
        if (!request.DataPrivacyConsent)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(CompleteLegacyClaimRequest.DataPrivacyConsent)] = ["Data privacy consent is required to activate your account."],
            }));
        }

        var (user, _) = await ResolveValidClaimAsync(request.UserId, request.Token, cancellationToken);
        if (user is null)
        {
            return BadRequest(new { message = InvalidLinkMessage });
        }

        // AddPasswordAsync runs the password validators and rotates the security stamp, which
        // invalidates this (and any other) claim link.
        var added = await userManager.AddPasswordAsync(user, request.NewPassword);
        if (!added.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(
                added.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        var now = DateTimeOffset.UtcNow;
        user.EmailConfirmed = true;
        user.DataPrivacyConsentAt = now;
        user.DataPrivacyConsentVersion = DataPrivacyConsent.CurrentVersion;
        user.LegacyClaimedAt = now;
        var updated = await userManager.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(
                updated.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        await auditLog.RecordAsync("legacy.claimed", user.Id, actorIp: null, "User", user.Id,
            JsonSerializer.Serialize(new { by = "self" }), cancellationToken);
        return Ok(await authResponses.CreateAsync(user));
    }

    private async Task<Member?> FindClaimableMemberAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        if (!LegacyAccount.IsUnclaimed(user))
        {
            return null;
        }

        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
        return member is null || member.Status == MembershipStatus.Deactivated ? null : member;
    }

    private async Task<(ApplicationUser? User, Member? Member)> ResolveValidClaimAsync(Guid userId, string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return (null, null);
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return (null, null);
        }

        var member = await FindClaimableMemberAsync(user, cancellationToken);
        if (member is null
            || !await userManager.VerifyUserTokenAsync(user, LegacyAccount.ClaimTokenProvider, LegacyAccount.ClaimTokenPurpose, token))
        {
            return (null, null);
        }

        return (user, member);
    }
}
