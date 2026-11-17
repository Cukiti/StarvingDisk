namespace StarvingDisk.Models;

public sealed class ScanOptions
{
    public bool IncludeSubfolders { get; init; }
    public int MaxFiles { get; init; } = 50_000;
    public int MaxDirectories { get; init; } = 10_000;
    public int MaxDepth { get; init; } = 64;
    public TimeSpan TimeBudget { get; init; } = TimeSpan.FromMinutes(2);

    public void Validate()
    {
        if (MaxFiles <= 0 || MaxDirectories <= 0 || MaxDepth < 0 || TimeBudget <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ScanOptions), "Los límites de análisis deben ser positivos (profundidad mínima 0).");
    }
}
