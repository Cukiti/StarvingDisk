namespace StarvingDisk.Models;

public sealed class ScanResult
{
    public required string FolderPath { get; init; }
    public required IReadOnlyList<FileItem> Files { get; init; }
    public FileIdentity? RootIdentity { get; init; }
    public DateTime CompletedUtc { get; init; } = DateTime.UtcNow;
    public int TotalFiles => Files.Count;
    public long TotalBytes => Files.Sum(f => f.SizeBytes);
    public StorageSummary? StorageSummary { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IncludesSubfolders { get; init; }
    public int VisitedDirectories { get; init; }
    public int ProtectedSkippedCount { get; init; }
    public int UnreadableCount { get; init; }
    public int DepthLimitedCount { get; init; }
    public int MountedVolumesSkippedCount { get; init; }
    public string? StopReason { get; init; }
    public bool IsPartial => ProtectedSkippedCount > 0 || UnreadableCount > 0 || DepthLimitedCount > 0 ||
        MountedVolumesSkippedCount > 0 || StopReason is not null;
    public IReadOnlyList<ScanIssue> Issues { get; init; } = [];
    public int TotalIssueCount { get; init; }
    public IReadOnlyList<FolderUsage> FolderUsages { get; init; } = [];
    public long? VolumeTotalBytes { get; init; }
    public long? VolumeUsedBytes { get; init; }
    public long? VolumeAvailableBytes { get; init; }
}
