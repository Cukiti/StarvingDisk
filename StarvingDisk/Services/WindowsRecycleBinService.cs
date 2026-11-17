using System.IO;
using System.Runtime.InteropServices;

namespace StarvingDisk.Services;

/// <summary>
/// Envía archivos a la papelera real de Windows y permite restaurarlos.
/// </summary>
public static class WindowsRecycleBinService
{
    private const int SsfBitBucket = 10;

    public static StarvingDisk.Models.RecycleReceipt SendToRecycleBin(string path) => ShellRecycleOperation.Recycle(path);
    internal static StarvingDisk.Models.RecycleReceipt SendToRecycleBin(string path, StarvingDisk.Models.FileItem? reviewed) =>
        ShellRecycleOperation.Recycle(path, reviewed);

    /// <summary>
    /// Restaura un archivo desde la papelera de Windows a su ruta original (o una única).
    /// </summary>
    public static string Restore(string originalPath, string? recycledPath = null, long? size = null,
        DateTime? modified = null, StarvingDisk.Models.FileIdentity? identity = null) =>
        ShellRecycleOperation.OnSta(() => RestoreCore(originalPath, recycledPath, size, modified, identity));

    private static string RestoreCore(string originalPath, string? recycledPath, long? size,
        DateTime? modified, StarvingDisk.Models.FileIdentity? identity)
    {
        if (string.IsNullOrWhiteSpace(originalPath))
            throw new ArgumentException("Ruta original vacía.", nameof(originalPath));

        var fileName = Path.GetFileName(originalPath);
        if (File.Exists(originalPath) || Directory.Exists(originalPath))
            throw new IOException("La ubicación original ya está ocupada. Revisa la Papelera manualmente para evitar un conflicto.");

        Type? shellType = Type.GetTypeFromProgID("Shell.Application")
            ?? throw new InvalidOperationException("No se pudo acceder a Shell.Application.");

        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("No se pudo crear Shell.Application.");

        dynamic recycleBin = shell.NameSpace(SsfBitBucket)
            ?? throw new InvalidOperationException("No se pudo abrir la papelera de Windows.");

        dynamic items = recycleBin.Items();
        int count = items.Count;

        dynamic? match = null;
        var matches = 0;
        for (var i = 0; i < count; i++)
        {
            dynamic item = items.Item(i);
            if ((bool)item.IsFolder) continue;
            string name = item.Name ?? string.Empty;
            string? location = TryGetOriginalLocation(recycleBin, item);
            if (!RecycleBinIdentity.MatchesReceipt(originalPath, name, location,
                recycledPath is null ? null : (string?)item.Path, recycledPath)) continue;
            matches++;
            match = item;
        }
        RecycleBinIdentity.EnsureUniqueMatch(matches);

        if (recycledPath is not null)
        {
            var info = new FileInfo(recycledPath);
            if (!info.Exists || (size is { } expectedSize && info.Length != expectedSize) ||
                (modified is { } expectedModified && info.LastWriteTimeUtc != expectedModified) ||
                (identity is { } expectedIdentity && new FileStorageInfoReader().Read(recycledPath, info.Length).Identity != expectedIdentity))
                throw new IOException("El elemento de papelera cambió o no se pudo verificar. Revisa la Papelera manualmente.");
        }

        // Restore / Restaurar / Undelete según idioma del sistema.
        var restored = TryInvokeRestore(match);
        if (!restored)
        {
            throw new IOException(
                $"No se pudo restaurar «{fileName}» desde la papelera. " +
                "Ábrela manualmente (icono de Papelera) y restaura el archivo.");
        }

        // Esperar un momento a que el shell complete la operación.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (File.Exists(originalPath))
            {
                var restoredInfo = new FileInfo(originalPath);
                if ((size is { } restoredSize && restoredInfo.Length != restoredSize) ||
                    (modified is { } restoredModified && restoredInfo.LastWriteTimeUtc != restoredModified) ||
                    (identity is { } restoredIdentity && new FileStorageInfoReader().Read(originalPath, restoredInfo.Length).Identity != restoredIdentity))
                    throw new IOException("El archivo aparecido en el origen no coincide con el registro de restauración. Revisa ambas ubicaciones manualmente.");
                return originalPath;
            }

            Thread.Sleep(50);
        }

        throw new IOException("Windows no confirmó la restauración. Revisa la Papelera y la ubicación original antes de volver a intentar.");
    }

    private static string? TryGetOriginalLocation(dynamic recycleBin, dynamic item)
    {
        try
        {
            string? original = item.ExtendedProperty("System.Recycle.DeletedFrom");
            if (!string.IsNullOrWhiteSpace(original) && Path.IsPathFullyQualified(original)) return original;
        }
        catch { }
        // Índices habituales de columna "Original Location" / "Ubicación original"
        int[] columnsToTry = [1, 2, 3, 4];
        foreach (var col in columnsToTry)
        {
            try
            {
                string? detail = recycleBin.GetDetailsOf(item, col);
                if (string.IsNullOrWhiteSpace(detail))
                    continue;

                // Filtrar cabeceras de columna y fechas
                if (Path.IsPathFullyQualified(detail.Trim()))
                    return detail;
            }
            catch
            {
                // ignorar
            }
        }

        return null;
    }

    private static bool TryInvokeRestore(dynamic item)
    {
        // Invoke the restore verb actually exposed by this item; an arbitrary verb name can be a no-op.
        try
        {
            dynamic verbsCollection = item.Verbs();
            int verbCount = verbsCollection.Count;
            for (var i = 0; i < verbCount; i++)
            {
                dynamic v = verbsCollection.Item(i);
                string name = (v.Name as string ?? string.Empty)
                    .Replace("&", "", StringComparison.Ordinal)
                    .Trim();

                if (new[] { "restore", "restaurar", "undelete", "wiederherstellen", "restaurer", "ripristina", "recuperar" }
                    .Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    v.DoIt();
                    return true;
                }
            }
        }
        catch
        {
            // sin verbos
        }

        return false;
    }

}
