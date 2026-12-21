namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>One row of the Members tab of PSMPE-legacy-members-clean.xlsx (columns written by
/// scripts/legacy-import/lib/columns.js). Plain data; validation lives in LegacyRowValidator.</summary>
public sealed class LegacyMemberRow
{
    public string MembershipNo { get; init; } = "";
    public DateOnly? JoinedOn { get; init; }
    public string FullNameAsListed { get; init; } = "";
    public string LastName { get; init; } = "";
    public string FirstName { get; init; } = "";
    public string MiddleInitial { get; init; } = "";
    public string Suffix { get; init; } = "";
    public string NameNote { get; init; } = "";
    public bool Deceased { get; init; }
    public string DeceasedOn { get; init; } = "";
    public string EmailAsListed { get; init; } = "";
    public string Email { get; init; } = "";
    public string Mobile { get; init; } = "";
    public string HousePhone { get; init; } = "";
    public string OfficePhone { get; init; } = "";
    public string Fax { get; init; } = "";
    public string BirthdateAsListed { get; init; } = "";
    public DateOnly? Birthdate { get; init; }
    public string PrcLicenseNo { get; init; } = "";
    public string OtherLicenses { get; init; } = "";
    public string MemberClass { get; init; } = "";
    public string ResidenceAddress { get; init; } = "";
    public string OfficeAddress { get; init; } = "";
    public string ChapterRaw { get; init; } = "";
    public string Status { get; init; } = "";
    public DateOnly? RenewalDueDate { get; init; }
    public string Photo { get; init; } = "";
    public bool Keep { get; init; }
    public string SourceSheet { get; init; } = "";
    public int SourceRow { get; init; }

    public string SourceRef => $"{SourceSheet}!{SourceRow}";
}
