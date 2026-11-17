namespace StarvingDisk.Models;

public enum OperationJournalState { Prepared, Completed, Failed, RestorePrepared, Restored }
public sealed record OperationFileSnapshot(long SizeBytes, DateTime CreatedUtc, DateTime ModifiedUtc, FileIdentity? Identity);
public sealed record OperationJournalRecord
{
    public int SchemaVersion { get; init; } = 1;
    public required Guid Id { get; init; }
    public required Guid SessionId { get; init; }
    public long Revision { get; init; }
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; init; } = DateTime.UtcNow;
    public required ActionType Type { get; init; }
    public required string SourcePath { get; init; }
    public required string PlannedPath { get; init; }
    public required OperationFileSnapshot Initial { get; init; }
    public OperationJournalState State { get; init; }
    public ActionLogEntry? Result { get; init; }
    public string? RestoredPath { get; init; }
    public string Error { get; init; } = "";
}
public sealed record OperationJournalListing(IReadOnlyList<OperationJournalRecord> Records,
    IReadOnlyList<string> Issues, bool IsPartial);
public sealed record OperationRecoveryPlan(Guid Id, long Revision, ActionType Type, string CurrentPath,
    string OriginalPath, long SizeBytes, DateTime ModifiedUtc, FileIdentity Identity)
{
    public VerifiedTransferReceipt? Transfer { get; init; }
}
