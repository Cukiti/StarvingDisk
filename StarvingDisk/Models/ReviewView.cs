namespace StarvingDisk.Models;

public enum ReviewView { All, Large, Pending, Changes }
public enum FileSort { Suggested, Largest, Oldest, Name, OldestAccess }
public sealed record FileSortOption(FileSort Value, string Label);
public enum FileDateFilter { All, Modified90, Modified365, Accessed90, Accessed365, AccessUnknown }
public sealed record FileDateFilterOption(FileDateFilter Value, string Label);
