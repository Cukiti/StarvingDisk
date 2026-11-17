using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

internal sealed record ScanBaselineEntry(string Path, long Bytes, long ModifiedTicks, FileIdentity? Identity);
internal sealed record ScanBaseline(int Version, string Root, bool Recursive, FileIdentity RootIdentity, DateTime CapturedUtc,
    IReadOnlyList<ScanBaselineEntry> Files);

// Metadata only. Complete compatible scans advance the reference; incomplete scans never do.
public sealed partial class ScanBaselineStore(string directory) : IBaselineCatalogStore
{
    public const int MaxFiles = 50_000, MaxRoots = 20;
    private const long MaxBytes = 16 * 1024 * 1024;
    private const long MaxTotalBytes = 64 * 1024 * 1024;
    private readonly string _directory = System.IO.Path.GetFullPath(directory);
    public Task<ScanChangesReport> ObserveAsync(ScanResult scan, CancellationToken token = default) =>
        Task.Run(() => Observe(scan, token), token);

    private ScanChangesReport Observe(ScanResult scan, CancellationToken token)
    {
        var fixedConfigurationOnly = scan.StopReason is null && scan.UnreadableCount == 0 && scan.DepthLimitedCount == 0 &&
            scan.ProtectedSkippedCount > 0 && scan.ProtectedSkippedCount == scan.Issues.Count && scan.TotalIssueCount == scan.Issues.Count &&
            scan.Issues.All(i => i.Kind == ScanIssueKind.Protected && i.Reason == "Configuración de carpeta de Windows" &&
                System.IO.Path.GetFileName(i.Path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase));
        if (scan.IsPartial && !fixedConfigurationOnly) return ScanChangesReport.Notice("Análisis parcial: no se comparan ausencias ni se cambia la referencia anterior. Completa otro análisis para ver cambios.");
        if (scan.RootIdentity is not { } identity) return ScanChangesReport.Notice("No se pudo verificar la identidad estable de la carpeta o unidad. No se cambió la referencia.");
        var root = CanonicalRoot(scan.FolderPath);
        var entries = scan.Files.Select(f => new ScanBaselineEntry(Relative(root, f.FullPath), f.SizeBytes, f.ModifiedUtc.Ticks, f.StorageInfo?.Identity)).ToArray();
        var current = new ScanBaseline(1, root, scan.IncludesSubfolders, identity, scan.CompletedUtc, entries);
        Validate(current, root, scan.IncludesSubfolders);
        if (fixedConfigurationOnly) foreach (var issue in scan.Issues) _ = Relative(root, issue.Path);
        token.ThrowIfCancellationRequested();
        EnsureDirectory();
        using var held = AtomicJsonFile.AcquireLock(System.IO.Path.Combine(_directory, "store.lock"));
        var path = SnapshotPath(root, scan.IncludesSubfolders);
        var previous = Load(path, root, scan.IncludesSubfolders);
        if (previous is not null && current.CapturedUtc <= previous.CapturedUtc)
            return ScanChangesReport.Notice("Ya existe una referencia igual o más reciente. No se sustituyó por este análisis.");
        var report = previous is null ? ScanChangesReport.Notice("Primera referencia guardada. Vuelve a analizar esta carpeta con el mismo alcance para descubrir cambios.")
            : previous.RootIdentity != identity ? ScanChangesReport.Notice("Cambió la identidad de la carpeta o unidad. Se inicia una referencia nueva, sin inferir archivos desaparecidos.")
            : Compare(previous, current, token);
        if (previous is null && Directory.EnumerateFiles(_directory, "*.json").Take(MaxRoots).Count() >= MaxRoots)
            return ScanChangesReport.Notice("Se alcanzó el límite de 20 referencias locales. Olvida una referencia antes de guardar otra carpeta o alcance.");
        var metadata = Directory.EnumerateFiles(_directory).Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".json.bak", StringComparison.OrdinalIgnoreCase)).Take(MaxRoots * 2 + 1).ToArray();
        long used = 0;
        foreach (var file in metadata) { RejectLink(file); used = checked(used + new FileInfo(file).Length); }
        var backupBytes = File.Exists(path + ".bak") ? new FileInfo(path + ".bak").Length : 0;
        if (metadata.Length > MaxRoots * 2 || used - backupBytes + MaxBytes > MaxTotalBytes)
            return report with { Status = "No se guardó la nueva referencia para respetar el límite local de metadatos. Se conserva la anterior; olvida referencias que ya no necesites." };
        token.ThrowIfCancellationRequested();
        try { AtomicJsonFile.Write(path, current, keepBackup: true, maxBytes: MaxBytes); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { return report with { Status = "No se pudo guardar la nueva referencia. Se conserva la anterior; el próximo análisis volverá a compararse con ella." }; }
        return fixedConfigurationOnly ? report with { Status = report.Status + " La única omisión es desktop.ini, configuración de Windows que siempre queda fuera de esta comparación." } : report;
    }
    public Task ForgetAsync(string root, bool recursive, CancellationToken token = default) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested(); EnsureDirectory();
        using var held = AtomicJsonFile.AcquireLock(System.IO.Path.Combine(_directory, "store.lock"));
        var path = SnapshotPath(CanonicalRoot(root), recursive);
        foreach (var target in new[] { path, path + ".bak" })
        {
            if (!File.Exists(target)) continue;
            RejectLink(target); File.Delete(target);
        }
    }, token);

    private void EnsureDirectory()
    {
        Directory.CreateDirectory(_directory); RejectLink(_directory);
        var lockPath = System.IO.Path.Combine(_directory, "store.lock");
        if (File.Exists(lockPath)) RejectLink(lockPath);
    }
    private static void RejectLink(string path)
    { if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("La referencia local contiene un enlace no admitido."); }
    private string SnapshotPath(string root, bool recursive) => System.IO.Path.Combine(_directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant() + "\n" + recursive))) + ".json");
    private static ScanBaseline? Load(string path, string root, bool recursive)
    {
        if (!File.Exists(path)) return null;
        var baseline = ReadBaseline(path);
        Validate(baseline, root, recursive);
        return baseline;
    }
    private static ScanBaseline ReadBaseline(string path)
    {
        RejectLink(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is < 1 or > MaxBytes) throw new InvalidDataException("Referencia fuera de sus límites.");
        var baseline = JsonSerializer.Deserialize<ScanBaseline>(file, new JsonSerializerOptions { RespectRequiredConstructorParameters = true }) ?? throw new InvalidDataException("Referencia vacía.");
        return baseline;
    }
    private static string CanonicalRoot(string path)
    {
        if (!System.IO.Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.IndexOf(':', 2) >= 0)
            throw new InvalidDataException("La referencia requiere una carpeta local.");
        return System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
    }
    private static string Relative(string root, string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var prefix = System.IO.Path.EndsInDirectorySeparator(root) ? root : root + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Ruta fuera del análisis.");
        return System.IO.Path.GetRelativePath(root, full);
    }
    private static void Validate(ScanBaseline baseline, string root, bool recursive)
    {
        if (baseline.Version != 1 || !string.Equals(baseline.Root, root, StringComparison.OrdinalIgnoreCase) || baseline.Recursive != recursive ||
            baseline.Files is null || baseline.Files.Count > MaxFiles || baseline.RootIdentity is { Low: 0, High: 0 } ||
            baseline.CapturedUtc.Kind != DateTimeKind.Utc || baseline.CapturedUtc < DateTime.UnixEpoch || baseline.CapturedUtc > DateTime.UtcNow.AddMinutes(5))
            throw new InvalidDataException("Referencia incompatible o incompleta.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in baseline.Files)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Path) || entry.Path.Length > 32767 || System.IO.Path.IsPathRooted(entry.Path) ||
                entry.Path.IndexOf(':') >= 0 || entry.Path.Split('\\', '/').Any(p => p is ".." or "." or "") ||
                entry.Path.Split('\\', '/').Any(p => p.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) ||
                System.IO.Path.GetFileName(entry.Path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                (!recursive && entry.Path.IndexOfAny(['\\', '/']) >= 0) || entry.Bytes < 0 || entry.ModifiedTicks < 0 || entry.ModifiedTicks > DateTime.MaxValue.Ticks || !seen.Add(entry.Path))
                throw new InvalidDataException("Entradas ambiguas en la referencia.");
        }
    }
    private static ScanChangesReport Compare(ScanBaseline before, ScanBaseline after, CancellationToken token)
    {
        var old = before.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var current = after.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var changes = new List<ScanChange>();
        long previousTotal = 0, currentTotal = 0;
        foreach (var item in before.Files) previousTotal = checked(previousTotal + item.Bytes);
        foreach (var item in after.Files)
        {
            token.ThrowIfCancellationRequested();
            currentTotal = checked(currentTotal + item.Bytes);
            if (!old.TryGetValue(item.Path, out var previous)) changes.Add(new(ScanChangeKind.Added, item.Path, 0, item.Bytes));
            else if (previous.Bytes != item.Bytes || previous.ModifiedTicks != item.ModifiedTicks ||
                (previous.Identity is { } a && item.Identity is { } b && a != b))
                changes.Add(new(ScanChangeKind.Modified, item.Path, previous.Bytes, item.Bytes));
        }
        foreach (var item in before.Files)
        {
            token.ThrowIfCancellationRequested();
            if (!current.ContainsKey(item.Path)) changes.Add(new(ScanChangeKind.NotSeen, item.Path, item.Bytes, 0));
        }
        string Folder(ScanBaselineEntry entry) => entry.Path.IndexOfAny(['\\', '/']) is var index && index >= 0 ? entry.Path[..index] : ".";
        var growth = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in before.Files) { var folder = Folder(item); growth[folder] = checked(growth.GetValueOrDefault(folder) - item.Bytes); }
        foreach (var item in after.Files) { var folder = Folder(item); growth[folder] = checked(growth.GetValueOrDefault(folder) + item.Bytes); }
        return new("Comparación con la última referencia completa. La referencia se actualizó para el próximo análisis.", true, before.CapturedUtc,
            changes.Count(c => c.Kind == ScanChangeKind.Added), changes.Count(c => c.Kind == ScanChangeKind.Modified), changes.Count(c => c.Kind == ScanChangeKind.NotSeen),
            checked(currentTotal - previousTotal), changes.OrderByDescending(c => Math.Max(c.PreviousBytes, c.CurrentBytes)).ThenBy(c => c.RelativePath, StringComparer.OrdinalIgnoreCase).Take(200).ToArray(),
            growth.Where(p => p.Value > 0).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Take(5)
                .Select(p => new FolderGrowth(p.Key == "." ? "Archivos de esta carpeta" : p.Key + System.IO.Path.DirectorySeparatorChar, p.Value) { InventoryPath = p.Key }).ToArray())
        { CurrentChangedPaths = changes.Where(c => c.HasCurrentFile).Select(c => c.RelativePath).ToArray() };
    }
}
