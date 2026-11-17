namespace StarvingDisk.Models;

public enum ActionType
{
    Move,
    Trash,
    DeletePermanently
}

public sealed class ActionLogEntry
{
    public Guid? JournalId { get; init; }
    public string PersistenceWarning { get; set; } = "";
    public required ActionType Type { get; init; }
    public required string OriginalPath { get; init; }
    public required string ResultPath { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public long? ResultSizeBytes { get; init; }
    public DateTime? ResultModifiedUtc { get; init; }
    public FileIdentity? ResultIdentity { get; init; }
    public VerifiedTransferReceipt? Transfer { get; init; }
    public bool ReviewedRecentFile { get; init; }
    public string? RecycleVolumeRoot { get; init; }
}

public sealed record VerifiedTransferReceipt(string SourceVolume, string DestinationVolume, string Fingerprint);
