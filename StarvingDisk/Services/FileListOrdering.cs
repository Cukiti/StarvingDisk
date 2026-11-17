using StarvingDisk.Models;

namespace StarvingDisk.Services;

public static class FileListOrdering
{
    private static readonly DateTime FileTimeEpoch = DateTime.FromFileTimeUtc(0);
    public const long LargeFileBytes = 100L * 1024 * 1024;
    public static bool MatchesView(FileItem file, ReviewView view, bool hasObservedChange = false) => view switch
    {
        ReviewView.Large => file.SizeBytes >= LargeFileBytes,
        ReviewView.Pending => file.UserDecision == FileDecision.ReviewLater,
        ReviewView.Changes => hasObservedChange,
        _ => true
    };

    public static bool MatchesDate(FileItem file, FileDateFilter filter, DateTime utcNow) => filter switch
    {
        FileDateFilter.Modified90 => IsAtLeast(file.ModifiedUtc, utcNow, 90),
        FileDateFilter.Modified365 => IsAtLeast(file.ModifiedUtc, utcNow, 365),
        FileDateFilter.Accessed90 => IsAtLeast(file.AccessedUtc, utcNow, 90),
        FileDateFilter.Accessed365 => IsAtLeast(file.AccessedUtc, utcNow, 365),
        FileDateFilter.AccessUnknown => file.AccessedUtc is null,
        _ => true
    };

    private static bool IsAtLeast(DateTime? stamp, DateTime now, int days) =>
        stamp is { } date && date > FileTimeEpoch && now - date >= TimeSpan.FromDays(days);

    public static IOrderedEnumerable<T> Sort<T>(IEnumerable<T> items, Func<T, FileItem> model, FileSort sort) => (sort switch
    {
        FileSort.Largest => items.OrderByDescending(i => model(i).SizeBytes),
        FileSort.Oldest => items.OrderBy(i => model(i).ModifiedUtc),
        FileSort.OldestAccess => items.OrderBy(i => model(i).AccessedUtc ?? DateTime.MaxValue),
        FileSort.Name => items.OrderBy(i => model(i).Name, StringComparer.OrdinalIgnoreCase),
        _ => items.OrderByDescending(i => model(i).IsSafeSuggestion).ThenByDescending(i => model(i).SizeBytes)
    }).ThenBy(i => model(i).FullPath, StringComparer.OrdinalIgnoreCase);
}
