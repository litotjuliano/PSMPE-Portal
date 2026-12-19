namespace PSMPE.Portal.Application.LegacyImport;

public sealed record LegacyImportOptions(string Batch, bool DryRun, string? PhotoDirectory, string? MaskEmailsInbox);

public enum LegacyImportResult { Created, WouldCreate, Skipped, Failed }

public sealed record LegacyImportOutcome(string MembershipNo, string SourceRef, LegacyImportResult Result, string? Detail);

public sealed record LegacyRollbackSummary(int Removed, int KeptBecauseOfActivity);

public interface ILegacyImportService
{
    Task<IReadOnlyList<LegacyImportOutcome>> ImportAsync(
        IReadOnlyList<LegacyMemberRow> rows, IReadOnlyDictionary<string, string> chapterMap,
        LegacyImportOptions options, CancellationToken cancellationToken = default);

    Task<LegacyRollbackSummary> RollbackAsync(string batch, CancellationToken cancellationToken = default);
}
