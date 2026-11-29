using ClosedXML.Excel;
using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyWorkbookTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("legacy-wb-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteWorkbook()
    {
        var path = Path.Combine(_dir, "clean.xlsx");
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Members");
        string[] headers = ["MembershipNo", "JoinedOn", "FullNameAsListed", "LastName", "FirstName", "MiddleInitial",
            "Email", "EmailAsListed", "Birthdate", "BirthdateAsListed", "Deceased", "Status", "RenewalDueDate",
            "Keep", "SourceSheet", "SourceRow", "ChapterRaw", "Photo"];
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        // Row 2: ISO text dates, as written by extract.js.
        object[] r2 = ["PE0001", "2017-03-06", "SANTOS, JUAN P.", "Santos", "Juan", "P.", "juan@example.com",
            "juan@example.com", "1978-05-21", "MAY. 21, 1978", "", "Expired", "", "Y", "main", "12", " naga ", "PE0001.jpg"];
        // Row 3: an admin typed real Excel dates and lower-case flags.
        object[] r3 = ["PE0002", "", "REYES, ANA", "Reyes", "Ana", "", "", "", new DateTime(1980, 1, 2), "1/2/1980", "y",
            "active", new DateTime(2026, 12, 31), "y", "main", "40", "", ""];
        for (var c = 0; c < r2.Length; c++) ws.Cell(2, c + 1).Value = XLCellValue.FromObject(r2[c]);
        for (var c = 0; c < r3.Length; c++) ws.Cell(3, c + 1).Value = XLCellValue.FromObject(r3[c]);

        var ch = wb.AddWorksheet("Chapters");
        ch.Cell(1, 1).Value = "ChapterRaw"; ch.Cell(1, 2).Value = "Count"; ch.Cell(1, 3).Value = "PortalChapter";
        ch.Cell(2, 1).Value = "NAGA"; ch.Cell(2, 2).Value = 3; ch.Cell(2, 3).Value = "Camarines Sur";
        ch.Cell(3, 1).Value = "SOROSOGON"; ch.Cell(3, 2).Value = 1; ch.Cell(3, 3).Value = "";
        wb.SaveAs(path);
        return path;
    }

    [Fact]
    public void Read_ParsesRowsAndChapterMap()
    {
        var wb = LegacyWorkbookReader.Read(WriteWorkbook());

        Assert.Equal(2, wb.Rows.Count);
        var a = wb.Rows[0];
        Assert.Equal("PE0001", a.MembershipNo);
        Assert.Equal(new DateOnly(2017, 3, 6), a.JoinedOn);
        Assert.Equal(new DateOnly(1978, 5, 21), a.Birthdate);
        Assert.True(a.Keep);
        Assert.False(a.Deceased);
        Assert.Equal("naga", a.ChapterRaw);
        Assert.Equal("main!12", a.SourceRef);

        var b = wb.Rows[1];
        Assert.Equal(new DateOnly(1980, 1, 2), b.Birthdate);
        Assert.Equal(new DateOnly(2026, 12, 31), b.RenewalDueDate);
        Assert.True(b.Deceased);
        Assert.True(b.Keep);
        Assert.Null(b.JoinedOn);

        Assert.Equal("Camarines Sur", wb.ChapterMap["NAGA"]);
        Assert.False(wb.ChapterMap.ContainsKey("SOROSOGON"));
    }

    [Fact]
    public void Read_MissingMembersSheet_Throws()
    {
        var path = Path.Combine(_dir, "empty.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("Other"); wb.SaveAs(path); }
        var ex = Assert.Throws<InvalidDataException>(() => LegacyWorkbookReader.Read(path));
        Assert.Contains("Members", ex.Message);
    }

    [Fact]
    public void ReportWriter_WritesOneRowPerOutcome()
    {
        var path = Path.Combine(_dir, "report.xlsx");
        LegacyImportReportWriter.Write(path, [
            new LegacyImportOutcome("PE0001", "main!12", LegacyImportResult.Created, null),
            new LegacyImportOutcome("PE0002", "main!40", LegacyImportResult.Skipped, "NAME_CHECK"),
        ]);

        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Report");
        Assert.Equal("MembershipNo", ws.Cell(1, 1).GetString());
        Assert.Equal("Skipped", ws.Cell(3, 3).GetString());
        Assert.Equal("NAME_CHECK", ws.Cell(3, 4).GetString());
        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
    }

    [Fact]
    public void Read_DuplicateHeader_ThrowsClearError()
    {
        var path = Path.Combine(_dir, "dup.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Members");
            ws.Cell(1, 1).Value = "MembershipNo";
            ws.Cell(1, 2).Value = "membershipno";
            wb.SaveAs(path);
        }

        var ex = Assert.Throws<InvalidDataException>(() => LegacyWorkbookReader.Read(path));
        Assert.Contains("appears more than once in the Members sheet", ex.Message);
    }
}
