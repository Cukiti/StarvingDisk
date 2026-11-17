using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace StarvingDisk.Services;

internal static class MountedVolumes
{
    internal static bool IsFolderMount(string path)
    {
        if (string.Equals(Path.GetPathRoot(path), path, StringComparison.OrdinalIgnoreCase))
            return false;
        var probe = new WindowsVolumeSpaceProbe();
        try
        {
            const FileAttributes mountAttributes = FileAttributes.Directory | FileAttributes.ReparsePoint;
            if ((File.GetAttributes(path) & mountAttributes) != mountAttributes) return false;
            var mount = Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
            if (!string.Equals(probe.GetVolumeRoot(mount), mount, StringComparison.OrdinalIgnoreCase)) return false;
            var volume = probe.GetVolumeIdentity(mount);
            return volume.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) &&
                ReadPaths(volume).Contains(mount, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            return false;
        }
    }

    internal static IEnumerable<string> EnumerateFolderOnlyMounts()
    {
        var volume = new StringBuilder(64);
        var search = FindFirstVolumeW(volume, (uint)volume.Capacity);
        if (search == new IntPtr(-1)) yield break;
        try
        {
            var protection = new ProtectionService();
            do
            {
                var paths = ReadPaths(volume.ToString());
                if (paths.Any(path => string.Equals(Path.GetPathRoot(path), path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                // One usable access path per volume avoids duplicating its capacity.
                var mount = paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(path =>
                    Directory.Exists(path) && IsFolderMount(path) && protection.GetPathProtectionReason(path) is null);
                if (mount is not null) yield return mount;
            } while (FindNextVolumeW(search, volume, (uint)volume.Capacity));
        }
        finally { FindVolumeClose(search); }
    }

    private static string[] ReadPaths(string volume)
    {
        var buffer = new char[512];
        if (!GetVolumePathNamesForVolumeNameW(volume, buffer, (uint)buffer.Length, out var required))
        {
            if (Marshal.GetLastWin32Error() != 234 || required > 1024 * 1024) return [];
            buffer = new char[required];
            if (!GetVolumePathNamesForVolumeNameW(volume, buffer, (uint)buffer.Length, out _)) return [];
        }
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr FindFirstVolumeW(StringBuilder name, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextVolumeW(IntPtr search, StringBuilder name, uint size);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindVolumeClose(IntPtr search);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNamesForVolumeNameW(string volume, [Out] char[] paths, uint length, out uint required);
}
