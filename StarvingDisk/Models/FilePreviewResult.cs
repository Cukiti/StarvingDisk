using System.Windows.Media.Imaging;

namespace StarvingDisk.Models;

public enum FilePreviewKind { None, Text, Image }
public sealed record FilePreviewResult(FilePreviewKind Kind, string Status, string Text = "",
    BitmapSource? Image = null, bool IsTruncated = false, long BytesRead = 0, int Width = 0, int Height = 0);

public sealed class FilePreviewOptions
{
    public int MaxTextBytes { get; init; } = 64 * 1024;
    public int MaxTextChars { get; init; } = 12_000;
    public int MaxTextLines { get; init; } = 160;
    public int MaxImageBytes { get; init; } = 8 * 1024 * 1024;
    public long MaxImagePixels { get; init; } = 16_000_000;
    public int MaxImageDimension { get; init; } = 8192;
    public int ThumbnailEdge { get; init; } = 512;
    public int CacheCapacity { get; init; } = 6;
    public TimeSpan TimeBudget { get; init; } = TimeSpan.FromSeconds(3);
    public void Validate()
    {
        if (MaxTextBytes is < 4 or > 1024 * 1024 || MaxTextChars is < 2 or > 100_000 ||
            MaxTextLines is < 1 or > 1000 || MaxImageBytes is < 32 or > 16 * 1024 * 1024 ||
            MaxImagePixels is < 1 or > 32_000_000 || MaxImageDimension is < 1 or > 16384 ||
            ThumbnailEdge is < 1 or > 1024 || CacheCapacity is < 0 or > 16 ||
            TimeBudget <= TimeSpan.Zero || TimeBudget > TimeSpan.FromSeconds(10))
            throw new ArgumentOutOfRangeException(nameof(FilePreviewOptions));
    }
}
