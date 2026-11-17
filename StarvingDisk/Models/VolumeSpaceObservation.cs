namespace StarvingDisk.Models;

public sealed record VolumeSpaceReading(string RootPath, string? VolumeId, long? TotalBytes,
    long? FreeBytes, long? AvailableBytes, DateTime MeasuredUtc, string? Error)
{
    public bool IsValid => Error is null && !string.IsNullOrWhiteSpace(VolumeId) && TotalBytes is > 0 &&
        FreeBytes is >= 0 && FreeBytes <= TotalBytes && AvailableBytes is >= 0 && AvailableBytes <= FreeBytes;
}

/// <summary>Observed free-space change, never an attribution of recovered space to this application.</summary>
public sealed record VolumeSpaceObservation(VolumeSpaceReading Before, VolumeSpaceReading After)
{
    public bool IsComparable => Before.IsValid && After.IsValid &&
        string.Equals(Before.VolumeId, After.VolumeId, StringComparison.OrdinalIgnoreCase) &&
        Before.TotalBytes == After.TotalBytes && After.MeasuredUtc >= Before.MeasuredUtc;
    public long? FreeSpaceDelta => IsComparable ? After.FreeBytes - Before.FreeBytes : null;
}
