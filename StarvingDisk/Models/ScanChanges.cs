namespace StarvingDisk.Models;

public enum ScanChangeKind { Added, Modified, NotSeen }
public sealed record ScanChange(ScanChangeKind Kind, string RelativePath, long PreviousBytes, long CurrentBytes)
{
    public bool HasCurrentFile => Kind is ScanChangeKind.Added or ScanChangeKind.Modified;
    public string KindText => Kind switch { ScanChangeKind.Added => "Nuevo", ScanChangeKind.Modified => "Metadatos cambiados", _ => "Ya no aparece" };
    public string SizeText => Kind == ScanChangeKind.NotSeen ? $"Antes: {Services.ClassificationService.FormatBytes(PreviousBytes)}"
        : Kind == ScanChangeKind.Added ? Services.ClassificationService.FormatBytes(CurrentBytes)
        : $"{Services.ClassificationService.FormatBytes(PreviousBytes)} → {Services.ClassificationService.FormatBytes(CurrentBytes)}";
}
public sealed record FolderGrowth(string RelativePath, long AddedLogicalBytes)
{
    public string InventoryPath { get; init; } = ".";
    public string SizeText => "+" + Services.ClassificationService.FormatBytes(AddedLogicalBytes);
}
public sealed record ScanChangesReport(string Status, bool Compared, DateTime? PreviousUtc, int Added, int Modified,
    int NotSeen, long LogicalDelta, IReadOnlyList<ScanChange> Changes, IReadOnlyList<FolderGrowth> Growth)
{
    public IReadOnlyList<string> CurrentChangedPaths { get; init; } = [];
    public static ScanChangesReport Notice(string status) => new(status, false, null, 0, 0, 0, 0, [], []);
}
