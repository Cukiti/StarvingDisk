using System.IO;
using System.Diagnostics;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class FileScanService
{
    private readonly IFileStorageInfoReader _storageReader;
    public FileScanService() : this(new FileStorageInfoReader()) { }
    public FileScanService(IFileStorageInfoReader storageReader) => _storageReader = storageReader;
    public async Task<ScanResult> ScanAsync(
        string folderPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default,
        ScanOptions? scanOptions = null,
        ScanPauseController? pauseController = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"No se encontró la carpeta: {folderPath}");

        var options = scanOptions ?? new ScanOptions();
        options.Validate();
        var root = LocalVolumeAliases.Resolve(folderPath);
        return await Task.Run(() => Scan(root, options, progress, pauseController, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    private ScanResult Scan(string root, ScanOptions options, IProgress<string>? progress,
        ScanPauseController? pause, CancellationToken token)
    {
        var wall = Stopwatch.StartNew();
        var firstFileTime = DateTime.FromFileTimeUtc(0);
        var rootReader = new FileStorageInfoReader();
        var rootIdentity = rootReader.ReadDirectoryIdentity(root);
        var active = Stopwatch.StartNew();
        var lastProgress = TimeSpan.MinValue;
        var files = new List<FileItem>();
        var issues = new List<ScanIssue>();
        var usage = new Dictionary<string, (int Count, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((root, 0));
        var protection = new ProtectionService();
        int visited = 0, protectedCount = 0, unreadable = 0, depthLimited = 0, issueCount = 0, mountedVolumesSkipped = 0;
        string? stopReason = null;
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0,
            ReturnSpecialDirectories = false
        };

        void Issue(string path, ScanIssueKind kind, string reason)
        {
            issueCount++;
            if (issues.Count < 100)
                issues.Add(new ScanIssue(path, kind, reason));
        }

        bool Checkpoint()
        {
            token.ThrowIfCancellationRequested();
            if (pause is not null)
            {
                active.Stop();
                pause.Wait(token);
                active.Start();
            }
            token.ThrowIfCancellationRequested();
            if (active.Elapsed < options.TimeBudget)
                return true;
            stopReason = "Se alcanzó el límite de tiempo de análisis";
            return false;
        }

        while (pending.Count > 0 && stopReason is null)
        {
            if (!Checkpoint()) break;
            var (directory, depth) = pending.Dequeue();
            var reason = protection.GetPathProtectionReason(directory);
            if (reason is not null)
            {
                protectedCount++;
                Issue(directory, ScanIssueKind.Protected, reason);
                continue;
            }

            visited++;
            try
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(directory, "*", enumeration))
                {
                    if (!Checkpoint()) break;
                    if (lastProgress == TimeSpan.MinValue || wall.Elapsed - lastProgress >= TimeSpan.FromMilliseconds(200))
                    {
                        progress?.Report($"{files.Count} archivos · {visited} carpetas · {directory}");
                        lastProgress = wall.Elapsed;
                    }

                    try
                    {
                        var attributes = File.GetAttributes(path);
                        var isDirectory = (attributes & FileAttributes.Directory) != 0;
                        if (isDirectory && !options.IncludeSubfolders) continue;
                        if (isDirectory && (attributes & FileAttributes.ReparsePoint) != 0 && MountedVolumes.IsFolderMount(path))
                        {
                            mountedVolumesSkipped++;
                            Issue(path, ScanIssueKind.VolumeBoundary, "Volumen montado. Usa su tarjeta de unidad o analiza esta carpeta por separado.");
                            continue;
                        }
                        reason = protection.GetPathProtectionReason(path);
                        if (reason is not null)
                        {
                            protectedCount++;
                            Issue(path, ScanIssueKind.Protected, reason);
                            continue;
                        }
                        if (isDirectory)
                        {
                            if (depth >= options.MaxDepth)
                            {
                                depthLimited++;
                                Issue(path, ScanIssueKind.DepthLimit, "No se descendió por el límite de profundidad");
                                continue;
                            }
                            if (visited + pending.Count >= options.MaxDirectories)
                            {
                                stopReason = "Se alcanzó el límite de carpetas";
                                break;
                            }
                            pending.Enqueue((path, depth + 1));
                            continue;
                        }
                        if (files.Count >= options.MaxFiles)
                        {
                            stopReason = "Se alcanzó el límite de archivos";
                            break;
                        }

                        var info = new FileInfo(path);
                        var length = info.Length;
                        var access = info.LastAccessTimeUtc;
                        var storage = _storageReader.Read(path, length);
                        var relative = Path.GetRelativePath(root, path);
                        var file = new FileItem
                        {
                            FullPath = info.FullName, Name = info.Name,
                            Extension = info.Extension.ToLowerInvariant(), RelativePath = relative,
                            SizeBytes = length, StorageInfo = storage, CreatedUtc = info.CreationTimeUtc,
                            ModifiedUtc = info.LastWriteTimeUtc,
                            AccessedUtc = access > firstFileTime ? access : null
                        };
                        files.Add(file);
                        var separator = relative.IndexOf(Path.DirectorySeparatorChar);
                        var zone = separator < 0 ? "." : relative[..separator];
                        var old = usage.GetValueOrDefault(zone);
                        usage[zone] = (old.Count + 1, old.Bytes + file.SizeBytes);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        unreadable++;
                        Issue(path, ScanIssueKind.Unreadable, ex.Message);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                Issue(directory, ScanIssueKind.Unreadable, ex.Message);
            }
        }

        token.ThrowIfCancellationRequested();
        if (stopReason is not null) Issue(root, ScanIssueKind.ResourceLimit, stopReason);
        long? capacity = null, used = null, available = null;
        try
        {
            var probe = new WindowsVolumeSpaceProbe();
            var reading = probe.Read(probe.GetVolumeRoot(root));
            capacity = reading.TotalBytes;
            used = reading.TotalBytes - reading.FreeBytes;
            available = reading.AvailableBytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception) { }

        return new ScanResult
        {
            RootIdentity = rootIdentity is not null && rootReader.ReadDirectoryIdentity(root) == rootIdentity ? rootIdentity : null,
            FolderPath = root, Files = files, IncludesSubfolders = options.IncludeSubfolders,
            Duration = wall.Elapsed, VisitedDirectories = visited,
            ProtectedSkippedCount = protectedCount, UnreadableCount = unreadable,
            DepthLimitedCount = depthLimited, MountedVolumesSkippedCount = mountedVolumesSkipped, StopReason = stopReason,
            Issues = issues, TotalIssueCount = issueCount,
            VolumeTotalBytes = capacity, VolumeUsedBytes = used, VolumeAvailableBytes = available,
            StorageSummary = StorageSummary.FromFiles(files),
            FolderUsages = usage.OrderByDescending(pair => pair.Value.Bytes)
                .Select(pair => new FolderUsage(pair.Key == "." ? root : Path.Combine(root, pair.Key),
                    pair.Key, pair.Value.Count, pair.Value.Bytes)).ToList()
        };
    }
}
