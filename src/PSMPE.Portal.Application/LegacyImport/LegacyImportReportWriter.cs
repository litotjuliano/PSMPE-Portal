using ClosedXML.Excel;

namespace PSMPE.Portal.Application.LegacyImport;

public static class LegacyImportReportWriter
{
    public static void Write(string path, IReadOnlyList<LegacyImportOutcome> outcomes)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Report");
        ws.Cell(1, 1).Value = "MembershipNo";
        ws.Cell(1, 2).Value = "Source";
        ws.Cell(1, 3).Value = "Result";
        ws.Cell(1, 4).Value = "Detail";
        ws.Row(1).Style.Font.Bold = true;

        for (var i = 0; i < outcomes.Count; i++)
        {
            var o = outcomes[i];
            ws.Cell(i + 2, 1).Value = o.MembershipNo;
            ws.Cell(i + 2, 2).Value = o.SourceRef;
            ws.Cell(i + 2, 3).Value = o.Result.ToString();
            ws.Cell(i + 2, 4).Value = o.Detail ?? "";
        }

        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
        wb.SaveAs(path);
    }
}
