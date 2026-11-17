using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace StarvingDisk.Services;

internal sealed class ApplicationObservationStore(string path)
{
    private const int MaxRecords = 4_096;
    private const int MaxBytes = 512 * 1_024;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(180);

    internal IReadOnlyDictionary<string, DateTimeOffset> Read(DateTimeOffset now)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaxBytes) throw new InvalidDataException("Historial de aplicaciones demasiado grande.");
            var entries = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(stream)
                ?? throw new InvalidDataException("Historial de aplicaciones vacío.");
            if (entries.Count > MaxRecords || entries.Keys.Any(key => key.Length != 64 || !key.All(Uri.IsHexDigit)))
                throw new InvalidDataException("Historial de aplicaciones inválido.");
            return entries.Where(entry => entry.Value <= now && entry.Value >= now - Retention).ToDictionary();
        }
        catch (FileNotFoundException) { return new Dictionary<string, DateTimeOffset>(); }
        catch (DirectoryNotFoundException) { return new Dictionary<string, DateTimeOffset>(); }
    }

    internal IReadOnlyDictionary<string, DateTimeOffset> Observe(IEnumerable<ApplicationReviewItem> items, DateTimeOffset now,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var lease = AtomicJsonFile.AcquireLock(path + ".lock");
        var saved = Read(now);
        var entries = new Dictionary<string, DateTimeOffset>(saved, StringComparer.Ordinal);
        foreach (var item in items.Where(item => item.ObservedRunning)) entries[Key(item)] = now;
        token.ThrowIfCancellationRequested();
        if (entries.Count > MaxRecords)
            entries = entries.OrderByDescending(entry => entry.Value).Take(MaxRecords).ToDictionary();
        if (entries.Count > 0 || File.Exists(path)) AtomicJsonFile.Write(path, entries, keepBackup: false, maxBytes: MaxBytes);
        return entries;
    }

    internal void Clear()
    {
        using var lease = AtomicJsonFile.AcquireLock(path + ".lock");
        File.Delete(path);
    }

    internal static string Key(ApplicationReviewItem item) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new[] { item.Registration.ToUpperInvariant(), item.Name, item.Publisher, item.Version })));
}
