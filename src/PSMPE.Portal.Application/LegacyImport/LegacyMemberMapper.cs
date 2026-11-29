using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.LegacyImport;

public static class LegacyMemberMapper
{
    private const int StreetMax = 128;
    private const int BusinessAddressMax = 512;
    private const int NotesMax = 2000;

    public static Member ToMember(LegacyMemberRow row, Guid userId, Guid? chapterId, DateTimeOffset now)
    {
        var joined = row.JoinedOn is { } j
            ? new DateTimeOffset(j.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) // Npgsql timestamptz requires offset 0
            : now;

        return new Member
        {
            UserId = userId,
            FirstName = Truncate(row.FirstName, 128) ?? "",
            MiddleName = Truncate(row.MiddleInitial, 128),
            LastName = Truncate(row.LastName, 128) ?? "",
            Suffix = Truncate(row.Suffix, 32),
            LegacyFullName = Truncate(row.FullNameAsListed, 256),
            Birthdate = row.Birthdate,
            MobileNumber = FirstMobile(row.Mobile),
            HousePhone = Truncate(row.HousePhone, 32),
            Street = Truncate(row.ResidenceAddress, StreetMax),
            Country = "Philippines",
            BusinessAddress = Truncate(row.OfficeAddress, BusinessAddressMax),
            PrcLicenseNo = Truncate(row.PrcLicenseNo, 64),
            PrcIdVerified = true, // a PE number was only issued after verification
            MembershipNo = row.MembershipNo.ToUpperInvariant(),
            MemberType = MemberTypes.Regular,
            ChapterId = chapterId,
            Status = ResolveStatus(row),
            RenewalDueDate = ResolveStatus(row) == MembershipStatus.Active ? row.RenewalDueDate : null,
            HasPortalAccess = false,
            SubmittedAt = joined,
            ApprovedAt = joined,
            LegacyMemberClass = Truncate(row.MemberClass, 32),
            LegacyNotes = BuildNotes(row),
        };
    }

    public static MembershipStatus ResolveStatus(LegacyMemberRow row)
    {
        if (row.Deceased) return MembershipStatus.Deactivated;
        return row.Status.Trim().ToLowerInvariant() switch
        {
            "active" => MembershipStatus.Active,
            "deactivated" => MembershipStatus.Deactivated,
            _ => MembershipStatus.Expired,
        };
    }

    private static string? BuildNotes(LegacyMemberRow row)
    {
        var lines = new List<string>();
        void Add(string label, string value) { if (!string.IsNullOrWhiteSpace(value)) lines.Add($"{label}: {value.Trim()}"); }

        if (FirstMobile(row.Mobile) != NullIfEmpty(row.Mobile)) Add("Mobile (full)", row.Mobile);
        Add("Other licenses", row.OtherLicenses);
        Add("Office phone", row.OfficePhone);
        Add("Fax", row.Fax);
        Add("Name note", row.NameNote);
        if (row.Deceased) lines.Add($"Deceased: {(row.DeceasedOn == "" ? "yes" : row.DeceasedOn)}");
        if (row.ResidenceAddress.Length > StreetMax) Add("Residence (full)", row.ResidenceAddress);
        if (row.OfficeAddress.Length > BusinessAddressMax) Add("Office (full)", row.OfficeAddress);
        Add("Source", row.SourceRef == "!0" ? "" : row.SourceRef);

        return lines.Count == 0 ? null : Truncate(string.Join("\n", lines), NotesMax);
    }

    private static string? FirstMobile(string mobile) =>
        Truncate(mobile.Split(['/', ',', ';']).Select(p => p.Trim()).FirstOrDefault(p => p != "") ?? "", 32);

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Truncate(string value, int max)
    {
        var v = NullIfEmpty(value);
        return v is null || v.Length <= max ? v : v[..max];
    }
}
