using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyAccountTests
{
    [Fact]
    public void IsUnclaimed_OnlyForLegacyAccountsWithoutClaimDate()
    {
        Assert.True(LegacyAccount.IsUnclaimed(new ApplicationUser { IsLegacyImport = true }));
        Assert.False(LegacyAccount.IsUnclaimed(new ApplicationUser { IsLegacyImport = true, LegacyClaimedAt = DateTimeOffset.UtcNow }));
        Assert.False(LegacyAccount.IsUnclaimed(new ApplicationUser { IsLegacyImport = false }));
    }

    [Fact]
    public void PlaceholderEmail_RoundTrips()
    {
        var email = LegacyAccount.PlaceholderEmail("PE0565");
        Assert.Equal("legacy-pe0565@invalid.local", email);
        Assert.True(LegacyAccount.IsPlaceholderEmail(email));
        Assert.True(LegacyAccount.IsPlaceholderEmail("LEGACY-PE0565@INVALID.LOCAL"));
        Assert.False(LegacyAccount.IsPlaceholderEmail("juan@example.com"));
        Assert.False(LegacyAccount.IsPlaceholderEmail(null));
    }

    [Fact]
    public void IdentityChecks_AreTheFourAgreedMethods() =>
        Assert.Equal(["PrcIdSeen", "Phone", "VideoCall", "WalkIn"], LegacyAccount.IdentityChecks);
}
