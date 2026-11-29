using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Rules shared by everything that touches an imported legacy account (see
/// docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md).</summary>
public static class LegacyAccount
{
    public const string PlaceholderDomain = "invalid.local";

    /// <summary>Identity token provider name and purpose for claim links (see LegacyClaimTokenProvider).</summary>
    public const string ClaimTokenProvider = "LegacyClaim";
    public const string ClaimTokenPurpose = "legacy-claim";

    /// <summary>Long on purpose: many legacy members are seniors who read email rarely.</summary>
    public static readonly TimeSpan ClaimLinkLifetime = TimeSpan.FromDays(14);

    /// <summary>How staff confirmed identity before an assisted activation.</summary>
    public static readonly string[] IdentityChecks = ["PrcIdSeen", "Phone", "VideoCall", "WalkIn"];

    /// <summary>An imported account nobody has activated yet. Nothing may email it except the
    /// claim flow, and it cannot sign in.</summary>
    public static bool IsUnclaimed(ApplicationUser user) => user.IsLegacyImport && user.LegacyClaimedAt is null;

    public static string PlaceholderEmail(string membershipNo) => $"legacy-{membershipNo.ToLowerInvariant()}@{PlaceholderDomain}";

    public static bool IsPlaceholderEmail(string? email) =>
        email is not null && email.EndsWith("@" + PlaceholderDomain, StringComparison.OrdinalIgnoreCase);
}
