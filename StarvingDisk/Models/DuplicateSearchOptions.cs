namespace StarvingDisk.Models;

public sealed class DuplicateSearchOptions
{
    public int MaxFiles { get; init; } = 50_000;
    public int MaxDirectories { get; init; } = 10_000;
    public int MaxDepth { get; init; } = 6;
    public int MaxCandidatesPerSize { get; init; } = 40;
    public int MaxIndexedFiles { get; init; } = 10_000;
    public TimeSpan IndexTimeBudget { get; init; } = TimeSpan.FromMinutes(2);
    public void Validate()
    {
        if (MaxFiles <= 0 || MaxDirectories <= 0 || MaxDepth < 0 || MaxCandidatesPerSize <= 0 ||
            MaxIndexedFiles <= 0 || IndexTimeBudget <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(DuplicateSearchOptions));
    }
}
