using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.WebAPI.Extensions;

namespace PSMPE.Portal.WebAPI.Services;

/// <summary>Creates a claim token, builds the /claim-account link and emails it. Used by the
/// public claim request and by staff ("send claim link").</summary>
public class LegacyClaimLinkSender(
    UserManager<ApplicationUser> userManager,
    IEmailSender emailSender,
    IApplicationDbContext db,
    IConfiguration configuration,
    ILogger<LegacyClaimLinkSender> logger)
{
    /// <returns>Whether the email went out, and the link (returned to callers as a dev link outside Production).</returns>
    public async Task<(bool Sent, string Link)> SendAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        var token = await userManager.GenerateUserTokenAsync(user, LegacyAccount.ClaimTokenProvider, LegacyAccount.ClaimTokenPurpose);
        var link = AuthLinks.LegacyClaim(configuration, user.Id, token);
        var membershipNo = await db.Members.Where(m => m.UserId == user.Id)
            .Select(m => m.MembershipNo).FirstOrDefaultAsync(cancellationToken);
        var (subject, html) = AuthEmails.LegacyClaim(user.DisplayName, membershipNo, link);

        try
        {
            await emailSender.SendEmailAsync(user.Email!, subject, html, cancellationToken);
            return (true, link);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // User id, not the address - keeps member emails out of the logs.
            logger.LogError(ex, "Failed to send legacy claim email for user {UserId}", user.Id);
            return (false, link);
        }
    }
}
