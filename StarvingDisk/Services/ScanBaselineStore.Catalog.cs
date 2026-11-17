using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class ScanBaselineStore
{
    public string ReferenceKey(string root, bool recursive) => Path.GetFileNameWithoutExtension(SnapshotPath(CanonicalRoot(root), recursive));
    public Task<BaselineCatalog> ListAsync(CancellationToken token = default) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        if (!Directory.Exists(_directory)) return new BaselineCatalog([], false, 0);
        EnsureDirectory();
        using var held = AtomicJsonFile.AcquireLock(Path.Combine(_directory, "store.lock"));
        var paths = Directory.EnumerateFiles(_directory).Where(p => !Path.GetFileName(p).Equals("store.lock", StringComparison.OrdinalIgnoreCase)).Take(101).ToArray();
        var truncated = paths.Length > 100;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unrecognized = 0;
        foreach (var path in paths.Take(100))
        {
            var name = Path.GetFileName(path);
            var key = name.EndsWith(".json.bak", StringComparison.OrdinalIgnoreCase) ? name[..^9]
                : name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name[..^5] : "";
            if (!ValidKey(key)) { unrecognized++; continue; }
            keys.Add(key.ToUpperInvariant());
        }
        var entries = new List<BaselineReference>();
        long inspected = 0;
        foreach (var key in keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(_directory, key + ".json");
            long bytes = 0;
            try
            {
                foreach (var file in new[] { path, path + ".bak" })
                    if (PartExists(file)) { bytes = checked(bytes + new FileInfo(file).Length); }
                if (bytes > MaxBytes * 2 || inspected + bytes > MaxTotalBytes)
                { truncated = true; entries.Add(new(key, null, null, null, null, bytes, "No revisado por límite de lectura. Se conserva para revisión manual.")); continue; }
                inspected += bytes;
                var stamp = Fingerprint(path, token);
                try
                {
                    var backupOnly = !PartExists(path);
                    var data = ReadBaseline(backupOnly ? path + ".bak" : path);
                    var root = CanonicalRoot(data.Root);
                    Validate(data, root, data.Recursive);
                    if (!string.Equals(ReferenceKey(root, data.Recursive), key, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("El nombre no corresponde a la referencia.");
                    entries.Add(new(key, root, data.Recursive, data.CapturedUtc, data.Files.Count, bytes,
                        backupOnly ? "Solo respaldo; no se usa como referencia activa." : "Referencia disponible para comparar.") { Stamp = stamp });
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or ArgumentException or NotSupportedException)
                { entries.Add(new(key, null, null, null, null, bytes, "Registro no verificable. Puedes olvidar solo estos metadatos locales.") { Stamp = stamp }); }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
            { entries.Add(new(key, null, null, null, null, bytes, "No se pudo revisar de forma segura. Actualiza o revísalo manualmente.")); }
        }
        return new BaselineCatalog(entries.OrderBy(e => e.FolderPath is null).ThenBy(e => e.FolderPath, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Recursive).ToArray(), truncated, unrecognized);
    }, token);

    public Task ForgetReferenceAsync(BaselineReference entry, CancellationToken token = default) => Task.Run(() =>
    {
        if (!ValidKey(entry.Key) || entry.Stamp is null) throw new InvalidDataException("Referencia no revisada.");
        token.ThrowIfCancellationRequested(); EnsureDirectory();
        using var held = AtomicJsonFile.AcquireLock(Path.Combine(_directory, "store.lock"));
        var path = Path.Combine(_directory, entry.Key.ToUpperInvariant() + ".json");
        if (!string.Equals(Fingerprint(path, token), entry.Stamp, StringComparison.Ordinal)) throw new IOException("La referencia cambió. Actualiza antes de olvidarla.");
        token.ThrowIfCancellationRequested();
        // Retain the active reference if deleting its backup fails. Never delete any original file.
        foreach (var target in new[] { path + ".bak", path })
            if (PartExists(target)) { RejectLink(target); File.Delete(target); }
    }, token);

    private static bool ValidKey(string? key) => key is { Length: 64 } && key.All(Uri.IsHexDigit);
    private static bool PartExists(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) throw new IOException("El registro o respaldo no es un archivo ordinario.");
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    private static string Fingerprint(string path, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in new[] { path, path + ".bak" })
        {
            token.ThrowIfCancellationRequested();
            if (!PartExists(file)) { hash.AppendData([0]); continue; }
            RejectLink(file);
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new InvalidDataException("Registro demasiado grande.");
            hash.AppendData([1]); hash.AppendData(BitConverter.GetBytes(stream.Length));
            var buffer = new byte[64 * 1024]; int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, read); }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
