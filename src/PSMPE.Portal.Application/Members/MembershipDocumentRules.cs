using System.Globalization;
using PSMPE.Portal.Application.Members.Dtos;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.Members;

/// <summary>
/// Who may get an ID card / certificate, and how member data is worded on them. Pure functions so the
/// generators and the download service share one answer. See docs/superpowers/specs/2026-12-20-membership-id-card-design.md.
/// </summary>
public static class MembershipDocumentRules
{
    // The Philippines has no DST, so a fixed offset is exact - and avoids Windows/Linux time-zone id differences.
    private static readonly TimeSpan Manila = TimeSpan.FromHours(8);

    /// <summary>Null when the member may have an ID card; otherwise the message to show the admin.</summary>
    public static string? IdCardBlocker(MemberDto m)
    {
        if (m.Status != MembershipStatus.Active || m.IsExpired)
        {
            return "Only active members can have an ID card or certificate.";
        }

        return string.IsNullOrWhiteSpace(m.MembershipNo) ? "This member has no Membership ID yet." : null;
    }

    /// <summary>As <see cref="IdCardBlocker"/>, plus the certificate number and issue date - blank for migrated members until typed.</summary>
    public static string? CertificateBlocker(MemberDto m) =>
        IdCardBlocker(m)
        ?? (string.IsNullOrWhiteSpace(m.CertificateNo) ? "Enter the certificate number on the member's edit form first." : null)
        ?? (m.CertificateIssuedOn is null ? "Enter the certificate issue date on the member's edit form first." : null);

    /// <summary>Migrated members keep the class from the Excel directory; portal registrations are Regular Members.</summary>
    public static string ClassLabel(MemberDto m) =>
        string.IsNullOrWhiteSpace(m.LegacyMemberClass) ? MemberTypes.Regular : m.LegacyMemberClass.Trim();

    /// <summary>The name line of the certificate: first name, last name and suffix, uppercase - no middle name,
    /// matching the template ("JUAN DELA CRUZ").</summary>
    public static string CertificateName(MemberDto m) =>
        Join(m.FirstName, m.LastName, m.Suffix).Replace(", ", " ").ToUpperInvariant();

    /// <summary>At most two uppercase lines: street part, then city/province + zip. Blank parts are skipped.</summary>
    public static string[] AddressLines(MemberDto m)
    {
        var line1 = Join(m.HouseNo, m.Street, m.Barangay);
        var line2 = Join(m.CityMunicipality, m.Province);
        if (!string.IsNullOrWhiteSpace(m.ZipCode))
        {
            line2 = $"{line2} {m.ZipCode.Trim()}".Trim();
        }

        return new[] { line1, line2 }.Where(l => l.Length > 0).Select(l => l.ToUpperInvariant()).ToArray();
    }

    private static string Join(params string?[] parts) =>
        string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    public static string IdDate(DateOnly? date) =>
        date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "-";

    /// <summary>The Philippine calendar day of an instant - what a member would read as "the day I was approved".</summary>
    public static DateOnly? ManilaDate(DateTimeOffset? instant) =>
        instant is null ? null : DateOnly.FromDateTime(instant.Value.ToOffset(Manila).DateTime);

    /// <summary>"Issued this 23rd day of November, 2026" - the certificate's issue line, from the admin-entered date.</summary>
    public static string OrdinalIssueDate(DateOnly d)
    {
        var suffix = (d.Day % 100) is >= 11 and <= 13
            ? "th"
            : (d.Day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"Issued this {d.Day}{suffix} day of {d.ToString("MMMM", CultureInfo.InvariantCulture)}, {d.Year}";
    }
}
