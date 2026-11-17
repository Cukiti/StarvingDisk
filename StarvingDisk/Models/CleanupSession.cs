namespace StarvingDisk.Models;

public sealed class CleanupSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string FolderPath { get; set; } = string.Empty;
    public int MovedCount { get; set; }
    public int TrashedCount { get; set; }
    public int DeletedPermanentlyCount { get; set; }
    public int FailedCount { get; set; }
    public int PendingCount { get; set; }
    public bool WasCancelled { get; set; }
    public long BytesTrashed { get; set; }
    public long BytesDeletedPermanently { get; set; }
    public long BytesSelectedForTrash { get; set; }
    public long BytesMoved { get; set; }
    public bool WasDryRun { get; set; }
    public string Summary { get; set; } = string.Empty;
    public IReadOnlyList<VolumeSpaceObservation> SpaceObservations { get; set; } = [];
}
