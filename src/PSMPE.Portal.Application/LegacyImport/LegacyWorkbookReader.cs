using System.Globalization;
using ClosedXML.Excel;

namespace PSMPE.Portal.Application.LegacyImport;

public sealed record LegacyWorkbook(IReadOnlyList<LegacyMemberRow> Rows, IReadOnlyDictionary<string, string> ChapterMap);

/// <summary>Reads PSMPE-legacy-members-clean.xlsx. Columns are found by header name, so admins may
/// reorder or hide columns. Dates may be ISO text (as extract.js writes them) or real Excel dates
/// (as an admin typing into the sheet produces).</summary>
public static class LegacyWorkbookReader
{
    public static LegacyWorkbook Read(string path)
    {
        using var wb = new XLWorkbook(path);
        if (!wb.TryGetWorksheet("Members", out var ws))
        {
            throw new InvalidDataException($"'{path}' has no 'Members' sheet.");
        }

        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in ws.Row(1).CellsUsed())
        {
            var name = cell.GetString().Trim();
            if (!headers.TryAdd(name, cell.Address.ColumnNumber))
            {
                throw new InvalidDataException($"Column '{name}' appears more than once in the Members sheet.");
            }
        }

        var rows = new List<LegacyMemberRow>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;

        for (var r = 2; r <= last; r++)
        {
            var row = ws.Row(r);
            string S(string name) => headers.TryGetValue(name, out var c) ? row.Cell(c).GetFormattedString().Trim() : "";
            DateOnly? D(string name) => headers.TryGetValue(name, out var c) ? ReadDate(row.Cell(c)) : null;
            bool Y(string name) => S(name).Equals("Y", StringComparison.OrdinalIgnoreCase);

            if (S("MembershipNo") == "" && S("FullNameAsListed") == "") continue;

            rows.Add(new LegacyMemberRow
            {
                MembershipNo = S("MembershipNo"),
                JoinedOn = D("JoinedOn"),
                FullNameAsListed = S("FullNameAsListed"),
                LastName = S("LastName"),
                FirstName = S("FirstName"),
                MiddleInitial = S("MiddleInitial"),
                Suffix = S("Suffix"),
                NameNote = S("NameNote"),
                Deceased = Y("Deceased"),
                DeceasedOn = S("DeceasedOn"),
                EmailAsListed = S("EmailAsListed"),
                Email = S("Email").ToLowerInvariant(),
                Mobile = S("Mobile"),
                HousePhone = S("HousePhone"),
                OfficePhone = S("OfficePhone"),
                Fax = S("Fax"),
                BirthdateAsListed = S("BirthdateAsListed"),
                Birthdate = D("Birthdate"),
                PrcLicenseNo = S("PrcLicenseNo"),
                OtherLicenses = S("OtherLicenses"),
                MemberClass = S("MemberClass"),
                ResidenceAddress = S("ResidenceAddress"),
                OfficeAddress = S("OfficeAddress"),
                ChapterRaw = S("ChapterRaw"),
                Status = S("Status"),
                RenewalDueDate = D("RenewalDueDate"),
                Photo = S("Photo"),
                Keep = Y("Keep"),
                SourceSheet = S("SourceSheet"),
                SourceRow = int.TryParse(S("SourceRow"), out var sr) ? sr : 0,
            });
        }

        return new LegacyWorkbook(rows, ReadChapterMap(wb));
    }

    private static Dictionary<string, string> ReadChapterMap(XLWorkbook wb)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!wb.TryGetWorksheet("Chapters", out var ws)) return map;

        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
        {
            var raw = ws.Cell(r, 1).GetString().Trim();
            var portal = ws.Cell(r, 3).GetString().Trim();
            if (raw != "" && portal != "") map[raw.ToUpperInvariant()] = portal;
        }
        return map;
    }

    private static DateOnly? ReadDate(IXLCell cell)
    {
        if (cell.DataType == XLDataType.DateTime) return DateOnly.FromDateTime(cell.GetDateTime());
        var text = cell.GetString().Trim();
        if (text == "") return null;
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : DateOnly.TryParseExact(text, ["M/d/yyyy", "MM/dd/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var us) ? us : null;
    }
}
