using System.Diagnostics;
using System.IO;
using System.Security;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>Bounded local search. Every proposed match is hashed again, never taken from FileItem.Hash.</summary>
public sealed class CrossFolderDuplicateService
{
    private readonly VerifiedFileHasher _hasher = new();
    private readonly ProtectionService _protection = new();
    private readonly DuplicateSearchOptions _options;
    public CrossFolderDuplicateService() : this(new DuplicateSearchOptions()) { }
    public CrossFolderDuplicateService(DuplicateSearchOptions options) { options.Validate(); _options = options; }

    public Task<DuplicateDetectionReport> DetectAsync(IList<FileItem> downloadFiles, IEnumerable<string> searchRoots,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var report = new DuplicateDetectionReport();
        var candidates = downloadFiles.Where(f => f.SizeBytes > 0 && !f.IsProtected &&
            f.StorageInfo?.LinkCount is not > 1 && f.MatchedRuleName is null && f.UserDecision == FileDecision.None)
            .Where(f => f.DuplicateGroupId is null || f.DuplicateGroupId.StartsWith("cross-", StringComparison.Ordinal)).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var file in candidates) VerifiedFileHasher.ClearPreviousResult(file);
        if (candidates.Count == 0) return report;
        var externalBySize = Index(candidates, downloadFiles, searchRoots, report, progress, cancellationToken);
        var matches = new List<(FileItem File, VerifiedFileHash Hash, FileItem Copy, VerifiedFileHash CopyHash)>();
        foreach (var file in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!externalBySize.TryGetValue(file.SizeBytes, out var externals)) continue;
            progress?.Report($"Cross-dup: {file.Name}");
            try
            {
                var hash = await _hasher.HashAsync(file, cancellationToken).ConfigureAwait(false);
                report.Verified(file.FullPath);
                foreach (var copy in externals)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var copyHash = await _hasher.HashAsync(copy, cancellationToken).ConfigureAwait(false);
                        report.Verified(copy.FullPath);
                        if (copyHash.Identity == hash.Identity)
                        {
                            report.AddIssue(copy.FullPath, DuplicateIssueKind.SharedIdentity, "Es la misma identidad de archivo, no una copia independiente.");
                            continue;
                        }
                        if (!string.Equals(hash.Hash, copyHash.Hash, StringComparison.Ordinal)) continue;
                        matches.Add((file, hash, copy, copyHash));
                        break;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                    { VerifiedFileHasher.ReportFailure(report, copy.FullPath, ex); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            { VerifiedFileHasher.ReportFailure(report, file.FullPath, ex); }
        }
        var valid = new List<(FileItem File, VerifiedFileHash Hash, FileItem Copy, VerifiedFileHash CopyHash)>();
        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _hasher.Validate(match.File, match.Hash);
                _hasher.Validate(match.Copy, match.CopyHash);
                valid.Add((match.File, match.Hash, match.Copy, match.CopyHash));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            { VerifiedFileHasher.ReportFailure(report, match.File.FullPath, ex); }
        }
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var match in valid)
        {
            var file = match.File;
            file.Hash = match.Hash.Hash;
            file.Category = FileCategory.Duplicates;
            file.SuggestedAction = SuggestedAction.KeepNewestDuplicate;
            file.IsDuplicateKeeper = false;
            file.IsSafeSuggestion = false;
            file.DuplicateGroupId = "cross-" + match.Hash.Hash;
            file.ExternalDuplicate = new(file.FullPath, match.Hash.Identity, match.Copy.FullPath,
                match.CopyHash.Identity, match.Copy.SizeBytes, match.Copy.CreatedUtc, match.Copy.ModifiedUtc, match.CopyHash.Hash);
            file.DuplicateToRetain = new(match.Copy.FullPath, match.CopyHash.Identity, match.Copy.SizeBytes, match.Copy.CreatedUtc, match.Copy.ModifiedUtc);
            file.Reason = $"Contenido principal idéntico en {match.Copy.FullPath}. Se volverá a comprobar la copia antes de retirarlo.";
            report.Confirmed(match.Hash.Hash);
        }
        return report;
    }, cancellationToken);

    private Dictionary<long, List<FileItem>> Index(IReadOnlyList<FileItem> candidates, IEnumerable<FileItem> inventory, IEnumerable<string> roots,
        DuplicateDetectionReport report, IProgress<string>? progress, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var sizes = candidates.Select(f => f.SizeBytes).ToHashSet();
        var ownPaths = inventory.Select(f => Path.GetFullPath(f.FullPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<(string Path, int Depth)>();
        var index = new Dictionary<long, List<FileItem>>();
        int visitedFiles = 0, indexedFiles = 0;
        void Limit(string path, string reason) => report.AddIssue(path, DuplicateIssueKind.ResourceLimit, reason);
        foreach (var root in roots)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                if (seenDirectories.Contains(full)) continue;
                if (seenDirectories.Count >= _options.MaxDirectories)
                { Limit(root, "Se alcanzó el límite de carpetas de búsqueda externa."); break; }
                seenDirectories.Add(full);
                pending.Enqueue((full, 0));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            { VerifiedFileHasher.ReportFailure(report, root, ex); }
        }
        while (pending.TryDequeue(out var entry))
        {
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed >= _options.IndexTimeBudget)
            { Limit(entry.Path, "Se alcanzó el límite de tiempo de indexación externa."); break; }
            if (_protection.GetPathProtectionReason(entry.Path) is { } protectedReason)
            { report.AddIssue(entry.Path, DuplicateIssueKind.Protected, protectedReason); continue; }
            progress?.Report($"Indexando: {entry.Path}");
            try
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(entry.Path, "*", new EnumerationOptions
                    { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false }))
                {
                    token.ThrowIfCancellationRequested();
                    if (clock.Elapsed >= _options.IndexTimeBudget)
                    { Limit(path, "Se alcanzó el límite de tiempo de indexación externa."); return index; }
                    try
                    {
                        if (_protection.GetPathProtectionReason(path) is { } reason)
                        { report.AddIssue(path, DuplicateIssueKind.Protected, reason); continue; }
                        if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                        {
                            if (entry.Depth >= _options.MaxDepth)
                            { Limit(path, "No se descendió por el límite de profundidad de búsqueda externa."); continue; }
                            if (seenDirectories.Contains(path)) continue;
                            if (seenDirectories.Count >= _options.MaxDirectories)
                            { Limit(path, "Se alcanzó el límite de carpetas de búsqueda externa."); continue; }
                            seenDirectories.Add(path);
                            pending.Enqueue((path, entry.Depth + 1));
                            continue;
                        }
                        if (visitedFiles >= _options.MaxFiles)
                        { Limit(path, "Se alcanzó el límite de archivos de búsqueda externa."); return index; }
                        visitedFiles++;
                        var full = Path.GetFullPath(path);
                        if (ownPaths.Contains(full) || !seenFiles.Add(full)) continue;
                        var info = new FileInfo(full);
                        if (!sizes.Contains(info.Length)) continue;
                        if (index.TryGetValue(info.Length, out var list) && list.Count >= _options.MaxCandidatesPerSize)
                        { Limit(path, "Se omitió un candidato por el límite de copias del mismo tamaño."); continue; }
                        if (indexedFiles >= _options.MaxIndexedFiles)
                        { Limit(path, "Se alcanzó el límite de candidatos externos indexados."); return index; }
                        if (list is null) index[info.Length] = list = [];
                        list.Add(VerifiedFileHasher.Capture(full));
                        indexedFiles++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                    { VerifiedFileHasher.ReportFailure(report, path, ex); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            { VerifiedFileHasher.ReportFailure(report, entry.Path, ex); }
        }
        return index;
    }

    public static IReadOnlyList<string> DefaultSearchRoots(string downloadsPath)
    {
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Archives")
        }.Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            .Where(r => !IsSameOrChild(r, downloadsPath) && !IsSameOrChild(downloadsPath, r))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
    private static bool IsSameOrChild(string path, string parent)
    {
        var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var prefix = Path.EndsInDirectorySeparator(b) ? b : b + Path.DirectorySeparatorChar;
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
