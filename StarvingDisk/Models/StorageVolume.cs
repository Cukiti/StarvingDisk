using System.IO;

namespace StarvingDisk.Models;

/// <summary>A measurement, not a promise of writable storage or recoverable space.</summary>
public sealed record StorageVolume(string RootPath, DriveType Type, string Label,
    long? TotalBytes, long? FreeBytes, long? AvailableBytes, string? UnavailableReason)
{
    public bool CanAnalyze => UnavailableReason is null && TotalBytes is > 0;
    public long? UsedBytes => TotalBytes - FreeBytes;
    public double UsedPercentage => TotalBytes is > 0 && UsedBytes is { } used
        ? 100d * used / TotalBytes.Value : 0;
}
