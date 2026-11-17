namespace StarvingDisk.Models;

/// <summary>
/// Regla de usuario. El patrón es un glob simple sobre el nombre del archivo (* y ?).
/// </summary>
public sealed class CustomRule
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Nueva regla";

    /// <summary>Glob sobre el nombre, p.ej. factura*.pdf o *setup*.exe</summary>
    public string Pattern { get; set; } = "*";

    /// <summary>Extensión opcional con punto, p.ej. .pdf (además del patrón).</summary>
    public string? Extension { get; set; }

    /// <summary>Edad mínima en días (null = sin filtro).</summary>
    public int? MinAgeDays { get; set; }

    /// <summary>Tamaño mínimo en bytes (null = sin filtro).</summary>
    public long? MinSizeBytes { get; set; }

    public SuggestedAction Action { get; set; } = SuggestedAction.Review;

    /// <summary>
    /// Destino para <see cref="SuggestedAction.MoveToCustom"/>.
    /// Soporta {Documents}, {Pictures}, {Videos}, {Music}, {Downloads}, {UserProfile}.
    /// </summary>
    public string? DestinationPath { get; set; }

    public FileCategory? Category { get; set; }

    /// <summary>Si true, se incluye en «Liberar lo seguro».</summary>
    public bool IsSafe { get; set; } = true;

    public bool IsEnabled { get; set; } = true;

    /// <summary>Menor número = mayor prioridad.</summary>
    public int Priority { get; set; }
}
