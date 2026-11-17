using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ClassificationService
{
    private static readonly HashSet<string> InstallerExt =
    [
        ".exe", ".msi", ".msix", ".appx", ".msixbundle", ".cab", ".apk", ".dmg", ".pkg"
    ];

    private static readonly HashSet<string> DocumentExt =
    [
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf",
        ".odt", ".ods", ".odp", ".csv", ".md", ".epub"
    ];

    private static readonly HashSet<string> ImageExt =
    [
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif",
        ".tif", ".tiff", ".svg", ".ico", ".raw", ".jfif"
    ];

    private static readonly HashSet<string> VideoExt =
    [
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".flv"
    ];

    private static readonly HashSet<string> AudioExt =
    [
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".opus"
    ];

    private static readonly HashSet<string> ArchiveExt =
    [
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".tgz"
    ];

    private static readonly HashSet<string> JunkExt =
    [
        ".tmp", ".temp", ".crdownload", ".part", ".partial", ".download",
        ".ds_store"
    ];

    private static readonly string[] InstallerNameHints =
    [
        "setup", "install", "installer", "update", "patch", "runtime", "redistributable", "x64", "x86"
    ];

    private static readonly string[] DocumentNameHints =
    [
        "factura", "invoice", "recibo", "receipt", "contrato", "contract",
        "cv", "resume", "curriculum", "presupuesto", "cotizacion", "quote"
    ];

    private const long LargeFileBytes = 100L * 1024 * 1024; // 100 MB
    private static readonly TimeSpan OldThreshold = TimeSpan.FromDays(30);
    private static readonly TimeSpan VeryOldThreshold = TimeSpan.FromDays(90);

    public void Classify(IList<FileItem> files, IReadOnlyList<CustomRule>? rules = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var orderedRules = rules?
            .Where(r => r.IsEnabled)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Name)
            .ToList() ?? [];

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ClassifySingle(file, now, orderedRules);
        }
    }

    private static void ClassifySingle(FileItem file, DateTime now, IReadOnlyList<CustomRule> rules)
    {
        if (file.IsProtected)
            return;

        var age = now - file.ModifiedUtc;
        var nameLower = file.Name.ToLowerInvariant();
        var ext = file.Extension;

        // Las reglas explícitas preceden a los indicios por extensión.
        if (TryApplyRule(file, age, rules))
            return;

        if (IsJunk(file, nameLower))
        {
            file.Category = FileCategory.Junk;
            file.SuggestedAction = SuggestedAction.Trash;
            file.Reason = "Posible temporal o descarga incompleta. Comprueba que ninguna aplicación lo necesite";
            file.IsSafeSuggestion = false;
            return;
        }

        if (ext is ".bak" or ".old" or ".log")
        {
            file.Category = FileCategory.Other;
            file.SuggestedAction = SuggestedAction.Review;
            file.Reason = "Puede ser un respaldo o registro importante. La extensión no determina si es basura";
            file.IsSafeSuggestion = false;
            return;
        }

        if (ext == ".exe" && !InstallerNameHints.Any(h => nameLower.Contains(h)))
        {
            file.Category = FileCategory.Other;
            file.SuggestedAction = SuggestedAction.Review;
            file.Reason = "Ejecutable: podría ser una aplicación portable. La antigüedad no demuestra desuso";
            file.IsSafeSuggestion = false;
            return;
        }

        if (InstallerExt.Contains(ext) || InstallerNameHints.Any(h => nameLower.Contains(h) && ext is ".exe" or ".msi"))
        {
            file.Category = FileCategory.Installers;
            if (age >= OldThreshold)
            {
                file.SuggestedAction = SuggestedAction.Trash;
                file.Reason = $"Posible instalador de {FormatAge(age)}. Comprueba si necesitas conservarlo";
                file.IsSafeSuggestion = false;
            }
            else
            {
                file.SuggestedAction = SuggestedAction.Review;
                file.Reason = "Instalador reciente — revisa · o Organizar → Aplicaciones (Ctrl+O)";
                file.IsSafeSuggestion = false;
            }
            return;
        }

        if (DocumentExt.Contains(ext) || DocumentNameHints.Any(h => nameLower.Contains(h)))
        {
            var organizer = new DocumentOrganizerService();
            // Destino provisional; "Organizar carpeta" usa la carpeta escaneada real.
            var sub = organizer.GetSubfolderName(file.Name, file.Extension);
            file.Category = FileCategory.Documents;
            file.SuggestedAction = SuggestedAction.MoveToDocuments;
            file.Reason = $"Organizar → {DisplayFolderLeaf(sub)} (Ctrl+O)";
            file.IsSafeSuggestion = true;
            return;
        }

        if (ImageExt.Contains(ext))
        {
            file.Category = FileCategory.Images;
            file.SuggestedAction = SuggestedAction.MoveToImages;
            file.Reason = nameLower.Contains("screenshot") || nameLower.Contains("captura") || nameLower.StartsWith("screen")
                ? "Captura · Organizar → Imágenes (Ctrl+O)"
                : "Organizar → Imágenes (Ctrl+O)";
            file.IsSafeSuggestion = true;
            return;
        }

        if (VideoExt.Contains(ext))
        {
            file.Category = FileCategory.Media;
            file.SuggestedAction = SuggestedAction.MoveToVideos;
            file.Reason = "Organizar → Vídeos (Ctrl+O)";
            file.IsSafeSuggestion = true;
            return;
        }

        if (AudioExt.Contains(ext))
        {
            file.Category = FileCategory.Media;
            file.SuggestedAction = SuggestedAction.MoveToMusic;
            file.Reason = "Organizar → Música (Ctrl+O)";
            file.IsSafeSuggestion = true;
            return;
        }

        if (ArchiveExt.Contains(ext))
        {
            file.Category = FileCategory.Archives;
            if (age >= OldThreshold)
            {
                file.SuggestedAction = SuggestedAction.Trash;
                file.Reason = $"Comprimido de {FormatAge(age)} — ¿ya lo descomprimiste?";
                file.IsSafeSuggestion = false;
            }
            else
            {
                file.SuggestedAction = SuggestedAction.MoveToArchives;
                file.Reason = "Organizar → Comprimidos (Ctrl+O)";
                file.IsSafeSuggestion = false;
            }
            return;
        }

        if (file.SizeBytes >= LargeFileBytes)
        {
            file.Category = FileCategory.Large;
            file.SuggestedAction = SuggestedAction.Review;
            file.Reason = $"Archivo grande ({FormatBytes(file.SizeBytes)})";
            file.IsSafeSuggestion = false;
            return;
        }

        if (age >= VeryOldThreshold)
        {
            file.Category = FileCategory.Old;
            file.SuggestedAction = SuggestedAction.Review;
            file.Reason = $"Sin tocar desde hace {FormatAge(age)}";
            file.IsSafeSuggestion = false;
            return;
        }

        file.Category = FileCategory.Other;
        file.SuggestedAction = SuggestedAction.Review;
        file.Reason = "Sin clasificación clara";
        file.IsSafeSuggestion = false;
    }

    private static bool TryApplyRule(FileItem file, TimeSpan age, IReadOnlyList<CustomRule> rules)
    {
        foreach (var rule in rules)
        {
            if (!RuleMatches(file, age, rule))
                continue;

            file.SuggestedAction = rule.Action;
            // Una regla heredada marcada como segura no debe preseleccionar eliminaciones.
            file.IsSafeSuggestion = rule.IsSafe && rule.Action is not
                (SuggestedAction.Review or SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate);
            file.MatchedRuleName = rule.Name;
            file.Category = rule.Category ?? InferCategoryFromAction(rule.Action, file.Extension);
            file.Reason = $"Regla «{rule.Name}»";

            if (rule.Action == SuggestedAction.MoveToCustom)
            {
                var dest = PathTokens.Expand(rule.DestinationPath);
                if (string.IsNullOrWhiteSpace(dest))
                {
                    file.SuggestedAction = SuggestedAction.Review;
                    file.IsSafeSuggestion = false;
                    file.Reason = $"Regla «{rule.Name}» sin carpeta destino válida";
                }
                else
                {
                    file.CustomDestination = dest;
                    file.Reason = $"Regla «{rule.Name}» → {dest}";
                }
            }

            return true;
        }

        return false;
    }

    private static bool RuleMatches(FileItem file, TimeSpan age, CustomRule rule)
    {
        if (!string.IsNullOrWhiteSpace(rule.Extension))
        {
            var ext = rule.Extension.StartsWith('.')
                ? rule.Extension
                : "." + rule.Extension;
            if (!string.Equals(file.Extension, ext, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!PathTokens.MatchesGlob(file.Name, rule.Pattern))
            return false;

        if (rule.MinAgeDays is int minDays && age.TotalDays < minDays)
            return false;

        if (rule.MinSizeBytes is long minSize && file.SizeBytes < minSize)
            return false;

        return true;
    }

    private static FileCategory InferCategoryFromAction(SuggestedAction action, string extension) => action switch
    {
        SuggestedAction.Trash => FileCategory.Junk,
        SuggestedAction.MoveToDocuments or SuggestedAction.MoveToCustom => FileCategory.Documents,
        SuggestedAction.MoveToImages => FileCategory.Images,
        SuggestedAction.MoveToVideos or SuggestedAction.MoveToMusic => FileCategory.Media,
        SuggestedAction.MoveToArchives => FileCategory.Archives,
        _ when extension is ".exe" or ".msi" => FileCategory.Installers,
        _ => FileCategory.Other
    };

    private static bool IsJunk(FileItem file, string nameLower)
    {
        if (JunkExt.Contains(file.Extension))
            return true;

        if (nameLower == ".ds_store")
            return true;

        if (nameLower.EndsWith(".crdownload") || nameLower.EndsWith(".part"))
            return true;

        // Descargas incompletas frecuentes
        if (nameLower.Contains(".download") && file.SizeBytes == 0)
            return true;

        return false;
    }

    public static string FormatAge(TimeSpan age)
    {
        if (age.TotalDays >= 365)
        {
            var y = (int)(age.TotalDays / 365);
            return y == 1 ? "1 año" : $"{y} años";
        }
        if (age.TotalDays >= 30)
        {
            var m = (int)(age.TotalDays / 30);
            return m == 1 ? "1 mes" : $"{m} meses";
        }
        if (age.TotalDays >= 2)
            return $"{(int)age.TotalDays} días";
        if (age.TotalDays >= 1)
            return "ayer";
        if (age.TotalHours >= 1)
            return $"{(int)age.TotalHours} h";
        if (age.TotalMinutes >= 1)
            return $"{(int)age.TotalMinutes} min";
        return "ahora";
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.##} {units[unit]}";
    }

    public static string CategoryDisplayName(FileCategory category) => category switch
    {
        FileCategory.All => "Todo",
        FileCategory.Installers => "Instaladores",
        FileCategory.Documents => "Documentos",
        FileCategory.Images => "Imágenes",
        FileCategory.Media => "Multimedia",
        FileCategory.Archives => "Comprimidos",
        FileCategory.Duplicates => "Duplicados",
        FileCategory.Junk => "Basura",
        FileCategory.Large => "Grandes",
        FileCategory.Old => "Antiguos",
        FileCategory.Other => "Otros",
        _ => category.ToString()
    };

    public static string ActionDisplayName(SuggestedAction action) => action switch
    {
        SuggestedAction.Review => "Revisar",
        SuggestedAction.Trash => "A papelera",
        SuggestedAction.MoveToDocuments => "Organizar",
        SuggestedAction.MoveToImages => "Org · Imágenes",
        SuggestedAction.MoveToVideos => "Org · Vídeos",
        SuggestedAction.MoveToMusic => "Org · Música",
        SuggestedAction.MoveToArchives => "Org · Comprimidos",
        SuggestedAction.MoveToCustom => "Organizar",
        SuggestedAction.KeepNewestDuplicate => "Dup. · papelera",
        _ => action.ToString()
    };

    /// <summary>Etiqueta UI de subcarpeta (disco puede ser sin tildes: Imagenes, Musica…).</summary>
    public static string DisplayFolderLeaf(string? leaf)
    {
        if (string.IsNullOrWhiteSpace(leaf))
            return string.Empty;
        return leaf.Trim() switch
        {
            "Imagenes" => "Imágenes",
            "Videos" => "Vídeos",
            "Musica" => "Música",
            "Aplicaciones" => "Apps",
            "Web_y_datos" => "Web y datos",
            _ => leaf.Trim()
        };
    }

    public static string ActionDisplayName(SuggestedAction action, string? customDestination)
    {
        if (action is SuggestedAction.MoveToCustom or SuggestedAction.MoveToDocuments
            && !string.IsNullOrWhiteSpace(customDestination))
        {
            var leaf = Path.GetFileName(customDestination.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(leaf))
                return "Organizar";
            return $"Org · {DisplayFolderLeaf(leaf)}";
        }

        return ActionDisplayName(action);
    }

    /// <summary>Etiquetas amigables para el editor de reglas (UI premium).</summary>
    public static string ActionEditorLabel(SuggestedAction action) => action switch
    {
        SuggestedAction.Review => "Solo revisar",
        SuggestedAction.Trash => "Enviar a papelera",
        SuggestedAction.MoveToDocuments => "Mover a Documentos",
        SuggestedAction.MoveToImages => "Mover a Imágenes",
        SuggestedAction.MoveToVideos => "Mover a Vídeos",
        SuggestedAction.MoveToMusic => "Mover a Música",
        SuggestedAction.MoveToArchives => "Mover a comprimidos",
        SuggestedAction.MoveToCustom => "Mover a carpeta personalizada",
        SuggestedAction.KeepNewestDuplicate => "Borrar duplicado",
        _ => action.ToString()
    };
}
