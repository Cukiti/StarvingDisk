using System.IO;
using System.Security;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>Small OS boundary so disconnection and permission errors can be tested without real devices.</summary>
public interface IStorageDrive
{
    string RootPath { get; }
    DriveType Type { get; }
    bool IsReady { get; }
    string Label { get; }
    long TotalBytes { get; }
    long FreeBytes { get; }
    long AvailableBytes { get; }
}

public sealed class DriveDiscoveryService
{
    private readonly Func<IEnumerable<IStorageDrive>> _enumerate;

    public DriveDiscoveryService() : this(() => DriveInfo.GetDrives().Select<DriveInfo, IStorageDrive>(d => new WindowsDrive(d))
        .Concat(MountedVolumes.EnumerateFolderOnlyMounts().Select(path => new WindowsMountedVolume(path)))) { }
    public DriveDiscoveryService(Func<IEnumerable<IStorageDrive>> enumerate) => _enumerate = enumerate;

    public Task<IReadOnlyList<StorageVolume>> DiscoverAsync(CancellationToken token = default) =>
        Task.Run<IReadOnlyList<StorageVolume>>(() =>
        {
            var result = new List<StorageVolume>();
            foreach (var drive in _enumerate())
            {
                token.ThrowIfCancellationRequested();
                var root = drive.RootPath;
                var type = DriveType.Unknown;
                try
                {
                    type = drive.Type;
                    // Never query capacity on network or optical drives in this local-only feature.
                    if (type is not (DriveType.Fixed or DriveType.Removable)) continue;
                    if (!drive.IsReady)
                    {
                        result.Add(Unavailable(root, type, "Unidad no disponible. Conéctala y actualiza."));
                        continue;
                    }
                    var total = drive.TotalBytes;
                    var free = drive.FreeBytes;
                    var available = drive.AvailableBytes;
                    if (total <= 0 || free < 0 || free > total || available < 0 || available > free)
                    {
                        result.Add(Unavailable(root, type, "La unidad no devolvió una medición válida. Actualiza para reintentar."));
                        continue;
                    }
                    result.Add(new StorageVolume(root, type, drive.Label, total, free, available, null));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or System.ComponentModel.Win32Exception)
                {
                    result.Add(Unavailable(root, type, "No se pudo consultar la unidad. Comprueba su conexión y permisos."));
                }
            }
            token.ThrowIfCancellationRequested();
            return result.OrderBy(v => v.RootPath, StringComparer.OrdinalIgnoreCase).ToArray();
        }, token);

    private static StorageVolume Unavailable(string root, DriveType type, string reason) =>
        new(root, type, "", null, null, null, reason);

    private sealed class WindowsDrive(DriveInfo drive) : IStorageDrive
    {
        public string RootPath => drive.Name;
        public DriveType Type => drive.DriveType;
        public bool IsReady => drive.IsReady;
        public string Label => drive.VolumeLabel;
        public long TotalBytes => drive.TotalSize;
        public long FreeBytes => drive.TotalFreeSpace;
        public long AvailableBytes => drive.AvailableFreeSpace;
    }

    private sealed class WindowsMountedVolume(string root) : IStorageDrive
    {
        private VolumeSpaceReading? _reading;
        private VolumeSpaceReading Reading => _reading ??= new WindowsVolumeSpaceProbe().Read(root);
        public string RootPath => root;
        public DriveType Type => WindowsVolumeSpaceProbe.GetDriveType(root);
        public bool IsReady => Directory.Exists(root) && MountedVolumes.IsFolderMount(root);
        public string Label => Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        public long TotalBytes => Reading.TotalBytes!.Value;
        public long FreeBytes => Reading.FreeBytes!.Value;
        public long AvailableBytes => Reading.AvailableBytes!.Value;
    }
}
