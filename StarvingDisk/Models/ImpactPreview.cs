namespace StarvingDisk.Models;

public sealed class ImpactPreview
{
    public int TotalFiles { get; init; }
    public int TrashCount { get; init; }
    public int MoveCount { get; init; }
    public int ReviewCount { get; init; }
    public int ProtectedCount { get; init; }
    public int ReviewedRecentCount { get; init; }
    public long BytesToTrash { get; init; }
    public long BytesToMove { get; init; }
    /// <summary>Compatibility alias for logical bytes proposed for recycling, never measured recovered space.</summary>
    public long BytesLiberable => BytesToTrash;
    public IReadOnlyList<ImpactGroup> Groups { get; init; } = [];
    public IReadOnlyList<string> SampleNames { get; init; } = [];
    public IReadOnlyList<ImpactItem> Items { get; init; } = [];
}

public sealed record ImpactItem(string SourcePath, string Name, long Bytes, string ActionLabel, string DestinationFolder)
{
    public string? RetainedPath { get; init; }
    public bool HasRetainedPath => RetainedPath is not null;
}

public sealed class ImpactGroup
{
    public required string Title { get; init; }
    public int Count { get; init; }
    public long Bytes { get; init; }
    public string ActionLabel { get; init; } = string.Empty;
}
