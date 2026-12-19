using System.Net.Mail;
using System.Text.RegularExpressions;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Blocking checks for the legacy import. Returns one problem list per input row (same
/// index). An empty list means the row may be imported. Rows with Keep = false get an empty list
/// unless their whole PE-number group has no kept version (DUP_ID_NO_KEEP), so the report shows why
/// that member was not imported.</summary>
public static partial class LegacyRowValidator
{
    private static readonly string[] ValidStatuses = ["", "active", "expired", "deactivated"];

    public static IReadOnlyList<IReadOnlyList<string>> Validate(IReadOnlyList<LegacyMemberRow> rows)
    {
        var problems = rows.Select(_ => new List<string>()).ToList();

        var keptIdCounts = rows.Where(r => r.Keep && r.MembershipNo != "")
            .GroupBy(r => r.MembershipNo.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Count());
        var keptEmailCounts = rows.Where(r => r.Keep && r.Email != "")
            .GroupBy(r => r.Email.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());
        var idsWithAKeptRow = rows.Where(r => r.Keep).Select(r => r.MembershipNo.ToUpperInvariant()).ToHashSet();
        var allIdCounts = rows.Where(r => r.MembershipNo != "")
            .GroupBy(r => r.MembershipNo.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Count());

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var p = problems[i];
            var id = r.MembershipNo.ToUpperInvariant();

            if (!r.Keep)
            {
                if (id != "" && allIdCounts[id] > 1 && !idsWithAKeptRow.Contains(id))
                {
                    p.Add("DUP_ID_NO_KEEP");
                }
                continue;
            }

            if (!MembershipNoRegex().IsMatch(r.MembershipNo)) p.Add("MISSING_ID");
            if (string.IsNullOrWhiteSpace(r.LastName) || string.IsNullOrWhiteSpace(r.FirstName)) p.Add("NAME_CHECK");
            if (r.Email != "" ? !IsValidEmail(r.Email) : r.EmailAsListed != "") p.Add("BAD_EMAIL");
            if ((r.BirthdateAsListed != "" && r.Birthdate is null)
                || r.Birthdate is { Year: < 1900 or > 2010 }) p.Add("BAD_BIRTHDATE");

            var status = r.Status.Trim().ToLowerInvariant();
            if (!ValidStatuses.Contains(status)) p.Add("BAD_STATUS");
            if (status == "active" && r.RenewalDueDate is null) p.Add("ACTIVE_NO_DATE");

            if (id != "" && keptIdCounts[id] > 1) p.Add("DUP_ID");
            if (r.Email != "" && keptEmailCounts[r.Email.ToLowerInvariant()] > 1) p.Add("DUP_EMAIL");
        }

        return problems;
    }

    public static bool IsValidEmail(string email) =>
        email.All(IsIdentityUserNameChar)
        && MailAddress.TryCreate(email, out var parsed)
        && string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase)
        && parsed.Host.Contains('.');

    // Identity's default AllowedUserNameCharacters; UserName = Email, so anything else cannot be imported.
    private static bool IsIdentityUserNameChar(char c) =>
        c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '.' or '_' or '@' or '+';

    [GeneratedRegex("^PE\\d{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex MembershipNoRegex();
}
