using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ProtectionService
{
    private static readonly string[] VolumeSystemDirectories = ["$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "EFI"];
    private static readonly string[] VolumeSystemFiles = ["pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT"];
    public void Apply(IList<FileItem> files, AppSettings settings, CancellationToken cancellationToken = default)
    {
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.StorageInfo?.LinkCount > 1)
            {
                Protect(file, "Enlace físico: varias rutas comparten el mismo archivo. Requiere revisión manual.");
                continue;
            }
            var protection = Evaluate(file.FullPath, file.ModifiedUtc, settings);
            if (protection.Reason is { } reason)
                Protect(file, reason, protection.Recent);
            else if (file.IsProtectedByRecency)
            {
                if (file.Reason == file.ProtectionReason) file.Reason = "";
                file.IsProtectedByRecency = false;
                file.IsProtected = false;
                file.ProtectionReason = null;
            }
        }
    }

    public string? GetProtectionReason(string path, DateTime modifiedUtc, AppSettings settings) =>
        Evaluate(path, modifiedUtc, settings).Reason;

    internal string? GetProtectionReason(string path, DateTime modifiedUtc, AppSettings settings, bool allowRecent)
    {
        var protection = Evaluate(path, modifiedUtc, settings);
        return allowRecent && protection.Recent ? null : protection.Reason;
    }

    private (string? Reason, bool Recent) Evaluate(string path, DateTime modifiedUtc, AppSettings settings)
    {
        var reason = GetPathProtectionReason(path);
        if (reason is not null)
            return (reason, false);

        if (settings.WhitelistPatterns is null)
            return ("No se pudo leer la lista de protección", false);

        if (settings.WhitelistPatterns.Where(p => !string.IsNullOrWhiteSpace(p))
            .Any(p => PathTokens.MatchesGlob(Path.GetFileName(path), p.Trim())))
            return ("Lista blanca (protegido)", false);

        if (settings.ProtectRecentDays > 0 &&
            (DateTime.UtcNow - modifiedUtc).TotalDays < settings.ProtectRecentDays)
            return ($"Reciente (< {settings.ProtectRecentDays} días) · requiere selección individual y confirmación", true);

        return (null, false);
    }

    public void EnsurePathAllowed(string path)
    {
        var reason = GetPathProtectionReason(path);
        if (reason is not null)
            throw new InvalidOperationException($"Operación bloqueada: {reason}.");
    }

    public string? GetPathProtectionReason(string path)
    {
        try
        {
            // Solo rutas locales absolutas, sin dispositivos ni alternate data streams.
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                path.StartsWith(@"\\", StringComparison.Ordinal) || path.IndexOf(':', 2) >= 0)
                return "Ruta no admitida para limpieza";

            var full = LocalVolumeAliases.Resolve(path);
            if (Path.GetFileName(full).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                return "Configuración de carpeta de Windows";
            var root = Path.GetPathRoot(full)!;
            var protectedRoots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppContext.BaseDirectory
            };

            if (IsVolumeSystemPath(full, root) ||
                protectedRoots.Where(p => !string.IsNullOrWhiteSpace(p)).Any(p => IsSameOrChild(full, p)))
                return "Carpeta del sistema, de aplicaciones o de datos internos";

            if (full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => part.Equals("AppData", StringComparison.OrdinalIgnoreCase)))
                return "Datos internos de aplicaciones (AppData)";

            // También verificar padres: la carpeta elegida podría ser una junction.
            for (string? current = full; current is not null; current = Path.GetDirectoryName(current))
            {
                try
                {
                    var attributes = File.GetAttributes(current);
                    if ((attributes & FileAttributes.Offline) != 0)
                        return "Enlace, carpeta redirigida o contenido no disponible localmente";
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        if (!MountedVolumes.IsFolderMount(current))
                            return "Enlace, carpeta redirigida o contenido no disponible localmente";
                        if (IsVolumeSystemPath(full, current) || MountContainsProtectedPath(full, current, protectedRoots))
                            return "Carpeta del sistema o datos internos del volumen montado";
                        continue;
                    }
                    if (!string.Equals(current, root, StringComparison.OrdinalIgnoreCase) &&
                        (attributes & FileAttributes.System) != 0)
                        return "Archivo o carpeta marcado como sistema";
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }

            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return "Windows denegó el acceso al comprobar la ruta. Revisa sus permisos";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return "No se pudo verificar la seguridad de la ruta";
        }
    }

    private static bool IsVolumeSystemPath(string path, string volumeRoot) =>
        VolumeSystemDirectories.Any(folder => IsSameOrChild(path, Path.Combine(volumeRoot, folder))) ||
        (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(path) ?? ""),
                        Path.TrimEndingDirectorySeparator(volumeRoot), StringComparison.OrdinalIgnoreCase) &&
         VolumeSystemFiles.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase));

    private static bool MountContainsProtectedPath(string path, string mount, IEnumerable<string> protectedPaths)
    {
        var probe = new WindowsVolumeSpaceProbe();
        var volume = probe.GetVolumeIdentity(probe.GetVolumeRoot(mount));
        foreach (var entry in protectedPaths.Where(entry => !string.IsNullOrWhiteSpace(entry)))
        {
            if (entry.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            var knownRoot = probe.GetVolumeRoot(entry);
            if (IsSameOrChild(path, Path.Combine(mount, Path.GetRelativePath(knownRoot, entry))) &&
                string.Equals(probe.GetVolumeIdentity(knownRoot), volume, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool IsSameOrChild(string path, string parent)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var prefix = Path.EndsInDirectorySeparator(normalized) ? normalized : normalized + Path.DirectorySeparatorChar;
        return string.Equals(path, normalized, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void Protect(FileItem file, string reason, bool recent = false)
    {
        file.IsProtected = true;
        file.IsProtectedByRecency = recent;
        file.ProtectionReason = reason;
        file.IsSafeSuggestion = false;
        file.SuggestedAction = SuggestedAction.Review;
        file.CustomDestination = null;
        file.Reason = reason;
    }
}
