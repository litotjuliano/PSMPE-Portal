using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyAccountFilterTests
{
    private static readonly ApplicationUser Normal = new() { DisplayName = "normal" };
    private static readonly ApplicationUser Unclaimed = new() { DisplayName = "unclaimed", IsLegacyImport = true };
    private static readonly ApplicationUser Claimed = new() { DisplayName = "claimed", IsLegacyImport = true, LegacyClaimedAt = DateTimeOffset.UtcNow };
    private static readonly ApplicationUser[] All = [Normal, Unclaimed, Claimed];

    private static string[] Names(LegacyAccountFilter? filter) =>
        All.AsQueryable().WhereLegacy(filter).Select(u => u.DisplayName).OrderBy(n => n).ToArray();

    [Fact]
    public void Users_AreFilteredByLegacyState()
    {
        Assert.Equal(["claimed", "normal", "unclaimed"], Names(null));
        Assert.Equal(["unclaimed"], Names(LegacyAccountFilter.Unclaimed));
        Assert.Equal(["claimed"], Names(LegacyAccountFilter.Claimed));
        Assert.Equal(["claimed", "unclaimed"], Names(LegacyAccountFilter.Any));
        Assert.Equal(["normal"], Names(LegacyAccountFilter.None));
    }

    [Fact]
    public void Members_AreFilteredByTheirUsersLegacyState()
    {
        var members = All.Select(u => new Member { User = u, FirstName = u.DisplayName, LastName = "x", MemberType = "x" }).AsQueryable();
        Assert.Equal(["unclaimed"], members.WhereLegacy(LegacyAccountFilter.Unclaimed).Select(m => m.FirstName).ToArray());
        Assert.Equal(["normal"], members.WhereLegacy(LegacyAccountFilter.None).Select(m => m.FirstName).ToArray());
    }
}
