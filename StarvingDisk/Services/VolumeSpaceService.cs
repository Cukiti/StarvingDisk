using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public interface IVolumeSpaceProbe
{
    string GetVolumeRoot(string path);
    VolumeSpaceReading Read(string root);
}

public sealed class WindowsVolumeSpaceProbe : IVolumeSpaceProbe
{
    public string GetVolumeRoot(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(path) || full.StartsWith(@"\\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0)
            throw new IOException("Solo se admiten rutas locales absolutas.");
        full = LocalVolumeAliases.Resolve(full);
        var root = new StringBuilder(32768);
        if (!GetVolumePathNameW(full, root, (uint)root.Capacity)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return root.ToString();
    }
    public VolumeSpaceReading Read(string root)
    {
        var id = GetVolumeIdentity(root);
        if (!GetDiskFreeSpaceExW(root, out var available, out var total, out var free))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return new(root, id, checked((long)total), checked((long)free), checked((long)available), DateTime.UtcNow, null);
    }

    internal string GetVolumeIdentity(string root)
    {
        var id = new StringBuilder(1024);
        if (!GetVolumeNameForVolumeMountPointW(root, id, (uint)id.Capacity))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return id.ToString();
    }

    internal static DriveType GetDriveType(string root) => (DriveType)GetDriveTypeW(root);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string path, StringBuilder root, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder name, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(string root, out ulong available, out ulong total, out ulong free);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetDriveTypeW(string root);
}

public sealed class VolumeSpaceService
{
    private readonly IVolumeSpaceProbe _probe;
    public VolumeSpaceService() : this(new WindowsVolumeSpaceProbe()) { }
    public VolumeSpaceService(IVolumeSpaceProbe probe) => _probe = probe;

    public IReadOnlyList<VolumeSpaceReading> Capture(IEnumerable<string> paths)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var readings = new List<VolumeSpaceReading>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var root = _probe.GetVolumeRoot(path);
                if (roots.Add(root)) readings.Add(ReadSafely(root));
            }
            catch (Exception ex) when (IsMeasurementError(ex)) { readings.Add(Unavailable(path, ex)); }
        }
        return readings;
    }
    public IReadOnlyList<VolumeSpaceObservation> Complete(IReadOnlyList<VolumeSpaceReading> before) =>
        before.Select(reading => new VolumeSpaceObservation(reading, ReadSafely(reading.RootPath))).ToArray();

    private VolumeSpaceReading ReadSafely(string root)
    {
        try { return _probe.Read(root); }
        catch (Exception ex) when (IsMeasurementError(ex)) { return Unavailable(root, ex); }
    }
    private static bool IsMeasurementError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        Win32Exception or ArgumentException or NotSupportedException or OverflowException or System.Security.SecurityException;
    private static VolumeSpaceReading Unavailable(string root, Exception _) =>
        new(root, null, null, null, null, DateTime.UtcNow, "No se pudo medir la unidad. Comprueba su conexión y permisos.");
}
