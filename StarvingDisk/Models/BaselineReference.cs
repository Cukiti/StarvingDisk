namespace StarvingDisk.Models;

public sealed record BaselineReference(string Key, string? FolderPath, bool? Recursive, DateTime? CapturedUtc,
    int? FileCount, long MetadataBytes, string Status)
{
    internal string? Stamp { get; init; }
    public bool CanForget => Stamp is not null;
    public string FolderText => FolderPath ?? "Registro sin carpeta identificable";
    public string ScopeText => Recursive is true ? "Con subcarpetas" : Recursive is false ? "Solo primer nivel" : "Alcance no verificable";
    public string DateText => CapturedUtc is { } at ? at.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "Fecha no verificable";
    public string FilesText => FileCount is { } count ? $"{count:N0} archivos registrados" : "Contenido del registro no verificable";
    public string SizeText => Services.ClassificationService.FormatBytes(MetadataBytes) + " de metadatos y respaldo";
}
public sealed record BaselineCatalog(IReadOnlyList<BaselineReference> References, bool Truncated, int Unrecognized)
{
    public string Status => References.Count == 0 && Unrecognized == 0 ? "No hay referencias guardadas. El primer análisis comparable creará una."
        : $"{References.Count} referencias mostradas · límite habitual: {Services.ScanBaselineStore.MaxRoots} carpetas/alcances." +
          (Truncated ? " Listado parcial por límite de lectura." : "") + (Unrecognized > 0 ? $" {Unrecognized} archivos no reconocidos se conservan sin acciones." : "");
}
