using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.WebAPI.Commands;

/// <summary>
/// `dotnet PSMPE.Portal.WebAPI.dll legacy-import ...` - imports the clean legacy workbook (or rolls
/// a batch back) using the app's own configuration and services, then exits without starting the
/// web server. See docs/legacy-import-runbook.md.
/// </summary>
public static class LegacyImportCommand
{
    public const string Name = "legacy-import";

    public const string Usage = """
        Usage:
          legacy-import --file <clean.xlsx> --batch <name> [--photos <dir>] [--dry-run] [--mask-emails <inbox>] [--report <out.xlsx>]
          legacy-import --rollback <batch>
        """;

    public sealed record Arguments(
        string? File, string? PhotoDirectory, string? Batch, bool DryRun, string? MaskEmailsInbox,
        string? ReportPath, string? RollbackBatch, string? Error);

    public static bool IsInvocation(string[] args) => args.Length > 0 && args[0] == Name;

    public static Arguments Parse(string[] args)
    {
        string? file = null, photos = null, batch = null, mask = null, report = null, rollback = null;
        var dryRun = false;

        for (var i = 1; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--file": file = Next(); break;
                case "--photos": photos = Next(); break;
                case "--batch": batch = Next(); break;
                case "--mask-emails": mask = Next(); break;
                case "--report": report = Next(); break;
                case "--rollback": rollback = Next(); break;
                case "--dry-run": dryRun = true; break;
                default: return Fail($"Unknown argument '{args[i]}'.");
            }
        }

        if (rollback is not null)
        {
            return file is not null || photos is not null || batch is not null || mask is not null || report is not null || dryRun
                ? Fail("--rollback cannot be combined with import options.")
                : new(null, null, null, false, null, null, rollback, null);
        }

        if (batch is not null && (string.IsNullOrWhiteSpace(batch) || batch.Length > 64)) return Fail("--batch must be 1–64 characters.");
        if (string.IsNullOrWhiteSpace(file)) return Fail("--file is required.");
        if (string.IsNullOrWhiteSpace(batch)) return Fail("--batch is required.");
        if (mask is not null && !LegacyRowValidator.IsValidEmail(mask)) return Fail("--mask-emails must be an email address.");

        return new(file, photos, batch, dryRun, mask, report, null, null);

        static Arguments Fail(string error) => new(null, null, null, false, null, null, null, error);
    }

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        var a = Parse(args);
        if (a.Error is not null)
        {
            await output.WriteLineAsync($"{a.Error}\n{Usage}");
            return 2;
        }

        using var scope = services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<ILegacyImportService>();

        if (a.RollbackBatch is not null)
        {
            var summary = await importer.RollbackAsync(a.RollbackBatch);
            await output.WriteLineAsync($"Rollback '{a.RollbackBatch}': removed {summary.Removed}, kept {summary.KeptBecauseOfActivity} with payments/registrations.");
            return 0;
        }

        var workbook = LegacyWorkbookReader.Read(a.File!);
        await output.WriteLineAsync($"Read {workbook.Rows.Count} rows from {a.File}{(a.DryRun ? " (DRY RUN - nothing will be written)" : "")}.");

        var outcomes = await importer.ImportAsync(workbook.Rows, workbook.ChapterMap,
            new LegacyImportOptions(a.Batch!, a.DryRun, a.PhotoDirectory, a.MaskEmailsInbox));

        var reportPath = a.ReportPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(a.File!))!,
            $"legacy-import-report-{a.Batch}-{DateTime.UtcNow:yyyyMMdd-HHmmss}{(a.DryRun ? "-dryrun" : "")}.xlsx");
        LegacyImportReportWriter.Write(reportPath, outcomes);

        foreach (var group in outcomes.GroupBy(o => o.Result).OrderBy(g => g.Key))
        {
            await output.WriteLineAsync($"{group.Key}: {group.Count()}");
        }
        await output.WriteLineAsync($"Report: {reportPath}");
        return outcomes.Any(o => o.Result == LegacyImportResult.Failed) ? 1 : 0;
    }
}
