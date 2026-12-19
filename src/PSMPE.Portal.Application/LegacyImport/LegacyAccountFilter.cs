using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Which accounts a list shows with respect to the legacy directory import. Bound from the
/// query string by name (e.g. <c>?legacy=Unclaimed</c>); omitted = everyone.</summary>
public enum LegacyAccountFilter
{
    /// <summary>Imported and not yet activated.</summary>
    Unclaimed,
    /// <summary>Imported and activated (self-claim or staff-assisted).</summary>
    Claimed,
    /// <summary>Every imported account.</summary>
    Any,
    /// <summary>Accounts that did not come from the import.</summary>
    None,
}

public static class LegacyAccountFilterExtensions
{
    public static IQueryable<ApplicationUser> WhereLegacy(this IQueryable<ApplicationUser> query, LegacyAccountFilter? filter) => filter switch
    {
        LegacyAccountFilter.Unclaimed => query.Where(u => u.IsLegacyImport && u.LegacyClaimedAt == null),
        LegacyAccountFilter.Claimed => query.Where(u => u.IsLegacyImport && u.LegacyClaimedAt != null),
        LegacyAccountFilter.Any => query.Where(u => u.IsLegacyImport),
        LegacyAccountFilter.None => query.Where(u => !u.IsLegacyImport),
        _ => query,
    };

    public static IQueryable<Member> WhereLegacy(this IQueryable<Member> query, LegacyAccountFilter? filter) => filter switch
    {
        LegacyAccountFilter.Unclaimed => query.Where(m => m.User.IsLegacyImport && m.User.LegacyClaimedAt == null),
        LegacyAccountFilter.Claimed => query.Where(m => m.User.IsLegacyImport && m.User.LegacyClaimedAt != null),
        LegacyAccountFilter.Any => query.Where(m => m.User.IsLegacyImport),
        LegacyAccountFilter.None => query.Where(m => !m.User.IsLegacyImport),
        _ => query,
    };
}
