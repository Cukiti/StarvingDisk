using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>
/// Crea subcarpetas dentro de la carpeta escaneada y mueve cada archivo
/// a la que le corresponde (PDF, Word, Apps, Imágenes, etc.).
/// </summary>
public sealed class DocumentOrganizerService
{
    private static readonly HashSet<string> OurFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PDF", "Word", "Excel", "PowerPoint", "Texto", "Facturas", "Contratos", "CV",
        "Imagenes", "Videos", "Musica", "Aplicaciones", "Comprimidos",
        "Libros", "Web_y_datos", "Otros", "Temporales", "StarvingDisk", "LimpiaDescargas"
    };

    private static readonly string[] InvoiceHints =
        ["factura", "invoice", "recibo", "receipt", "ticket", "boleta"];

    private static readonly string[] ContractHints =
        ["contrato", "contract", "acuerdo", "agreement"];

    private static readonly string[] CvHints =
        ["cv", "resume", "curriculum", "vitae"];

    private static readonly string[] InstallerHints =
        ["setup", "install", "installer", "update", "runtime", "redistributable"];

    /// <summary>
    /// Raíz de organización: por defecto la carpeta que el usuario escaneó
    /// (ej. Documentos). Ahí se crean PDF\, Word\, Aplicaciones\…
    /// </summary>
    public string GetOrganizationRoot(string? scanFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(scanFolder) && Directory.Exists(scanFolder))
            return Path.GetFullPath(scanFolder);

        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    public bool IsDocument(FileItem file) =>
        !file.IsProtected && !file.IsInventoryOnly && file.ProjectId is null && IsDocumentExtension(file.Extension);

    public bool IsDocumentExtension(string extension)
    {
        var ext = extension.ToLowerInvariant();
        return ext is ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx"
            or ".txt" or ".rtf" or ".odt" or ".ods" or ".odp" or ".csv" or ".md" or ".epub"
            or ".xml" or ".json" or ".html" or ".htm";
    }

    /// <summary>
    /// Nombre de la subcarpeta según extensión y nombre del archivo.
    /// </summary>
    public string GetSubfolderName(string fileName, string extension)
    {
        var nameLower = fileName.ToLowerInvariant();
        var ext = extension.ToLowerInvariant();

        // Por nombre (más específico)
        if (InvoiceHints.Any(h => nameLower.Contains(h)))
            return "Facturas";
        if (ContractHints.Any(h => nameLower.Contains(h)))
            return "Contratos";
        if (CvHints.Any(h => nameLower.Contains(h)))
            return "CV";

        // Instaladores / apps
        if (ext is ".exe" or ".msi" or ".msix" or ".appx" or ".msixbundle" or ".apk" or ".cab")
            return "Aplicaciones";
        if (InstallerHints.Any(h => nameLower.Contains(h)) && ext is ".exe" or ".msi")
            return "Aplicaciones";

        // Documentos
        if (ext == ".pdf") return "PDF";
        if (ext is ".doc" or ".docx" or ".odt" or ".rtf") return "Word";
        if (ext is ".xls" or ".xlsx" or ".ods" or ".csv") return "Excel";
        if (ext is ".ppt" or ".pptx" or ".odp") return "PowerPoint";
        if (ext is ".txt" or ".md" or ".log") return "Texto";
        if (ext == ".epub") return "Libros";
        if (ext is ".html" or ".htm" or ".xml" or ".json") return "Web_y_datos";

        // Multimedia
        if (ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".heic"
            or ".tif" or ".tiff" or ".svg" or ".ico" or ".jfif" or ".raw")
            return "Imagenes";
        if (ext is ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm" or ".m4v" or ".flv")
            return "Videos";
        if (ext is ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".m4a" or ".wma" or ".opus")
            return "Musica";

        // Comprimidos
        if (ext is ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".iso" or ".tgz")
            return "Comprimidos";

        // Temporales / basura
        if (ext is ".tmp" or ".temp" or ".crdownload" or ".part" or ".partial" or ".download"
            or ".bak" or ".old")
            return "Temporales";

        return "Otros";
    }

    public string GetDestinationFolder(string organizationRoot, string fileName, string extension)
    {
        var sub = GetSubfolderName(fileName, extension);
        return Path.Combine(organizationRoot, sub);
    }

    public string GetDestinationFolder(string organizationRoot, FileItem file) =>
        GetDestinationFolder(organizationRoot, file.Name, file.Extension);

    // Compat: Documentos\StarvingDisk (clasificación genérica sin carpeta de escaneo)
    public string GetDestinationFolder(string fileName, string extension) =>
        GetDestinationFolder(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StarvingDisk"),
            fileName,
            extension);

    public string GetDestinationFolder(FileItem file) =>
        GetDestinationFolder(file.Name, file.Extension);

    /// <summary>
    /// Crea en <paramref name="root"/> las subcarpetas necesarias.
    /// </summary>
    public IReadOnlyList<string> EnsureFolderStructure(
        string root,
        IEnumerable<string>? onlyTheseSubfolders = null)
    {
        Directory.CreateDirectory(root);
        var created = new List<string> { root };

        IEnumerable<string> subs = onlyTheseSubfolders?.Where(s => !string.IsNullOrWhiteSpace(s))
            ?? OurFolderNames.Where(n => n != "StarvingDisk");

        foreach (var sub in subs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(root, SanitizeFolderName(sub));
            Directory.CreateDirectory(path);
            created.Add(path);
        }

        return created;
    }

    public string CreateCustomFolder(string parentRoot, string folderName)
    {
        var path = ResolveCustomFolder(parentRoot, folderName);
        Directory.CreateDirectory(path);
        return path;
    }

    public string ResolveCustomFolder(string parentRoot, string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            throw new ArgumentException("El nombre de la carpeta no puede estar vacío.");

        var path = Path.Combine(
            string.IsNullOrWhiteSpace(parentRoot) ? GetOrganizationRoot() : parentRoot,
            SanitizeFolderName(folderName.Trim()));
        new ProtectionService().EnsurePathAllowed(path);
        return path;
    }

    /// <summary>Crea carpeta bajo Documentos\StarvingDisk (API anterior).</summary>
    public string CreateCustomFolder(string folderName) =>
        CreateCustomFolder(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StarvingDisk"),
            folderName);

    /// <summary>
    /// Marca TODOS los archivos del escaneo para moverlos a subcarpetas
    /// dentro de <paramref name="organizationRoot"/> (la carpeta del usuario).
    /// </summary>
    public int PrepareFolderOrganization(IList<FileItem> files, string organizationRoot)
    {
        var rootFull = Path.GetFullPath(organizationRoot);
        var count = 0;

        foreach (var file in files)
        {
            if (file.IsProtected || file.IsInventoryOnly || file.ProjectId is not null)
                continue;

            // No reorganizar basura prioritaria a papelera si el usuario prefiere ordenar;
            // los temporales van a carpeta Temporales.
            var dest = GetDestinationFolder(rootFull, file);

            // Si el archivo ya está dentro de su carpeta destino, no mover
            var currentDir = Path.GetDirectoryName(file.FullPath);
            if (currentDir is not null &&
                string.Equals(Path.GetFullPath(currentDir), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                continue;

            // No mover si el archivo ya está en una subcarpeta de organización
            // y el usuario re-escaneó (solo escaneamos un nivel, así que esto es por si acaso)
            if (IsAlreadyInOrganizedSubfolder(file.FullPath, rootFull))
                continue;

            var sub = Path.GetFileName(dest);
            file.SuggestedAction = SuggestedAction.MoveToCustom;
            file.CustomDestination = dest;
            file.IsSafeSuggestion = true;
            file.Reason = $"Organizar → {sub}";
            file.Category = MapCategory(sub);
            count++;
        }

        return count;
    }

    /// <summary>Solo documentos (botón legado).</summary>
    public int PrepareDocumentsForOrganization(IList<FileItem> files, string? organizationRoot = null)
    {
        var root = GetOrganizationRoot(organizationRoot);
        var count = 0;
        foreach (var file in files)
        {
            if (!IsDocument(file))
                continue;
            if (file.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)
                continue;

            var dest = GetDestinationFolder(root, file);
            file.Category = FileCategory.Documents;
            file.SuggestedAction = SuggestedAction.MoveToCustom;
            file.CustomDestination = dest;
            file.IsSafeSuggestion = true;
            file.IsProtected = false;
            file.Reason = $"Organizar → {Path.GetFileName(dest)}";
            count++;
        }

        return count;
    }

    private static bool IsAlreadyInOrganizedSubfolder(string filePath, string root)
    {
        try
        {
            var full = Path.GetFullPath(filePath);
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                return false;

            var relative = full[rootFull.Length..];
            var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            return OurFolderNames.Contains(first);
        }
        catch
        {
            return false;
        }
    }

    private static FileCategory MapCategory(string subfolder) => subfolder switch
    {
        "PDF" or "Word" or "Excel" or "PowerPoint" or "Texto" or "Facturas"
            or "Contratos" or "CV" or "Libros" or "Web_y_datos" => FileCategory.Documents,
        "Imagenes" => FileCategory.Images,
        "Videos" or "Musica" => FileCategory.Media,
        "Aplicaciones" => FileCategory.Installers,
        "Comprimidos" => FileCategory.Archives,
        "Temporales" => FileCategory.Junk,
        _ => FileCategory.Other
    };

    public static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        cleaned = cleaned.Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(cleaned) ? "Nueva_carpeta" : cleaned;
    }

    public static IReadOnlyList<string> DescribeStructure() =>
    [
        "PDF · documentos PDF",
        "Word · .doc, .docx…",
        "Excel · .xls, .xlsx, .csv…",
        "PowerPoint · presentaciones",
        "Texto · .txt, .md…",
        "Facturas / Contratos / CV · por nombre del archivo",
        "Imágenes · fotos y capturas (carpeta Imagenes)",
        "Vídeos / Música · multimedia",
        "Aplicaciones · .exe, .msi…",
        "Comprimidos · .zip, .rar…",
        "Temporales / Otros"
    ];
}
