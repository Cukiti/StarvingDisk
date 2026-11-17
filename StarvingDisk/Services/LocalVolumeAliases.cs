using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace StarvingDisk.Services;

internal static class LocalVolumeAliases
{
    private const string DosPathPrefix = @"\??\";

    public static string Resolve(string path)
    {
        var full = Path.GetFullPath(path);
        for (var depth = 0; depth < 8; depth++)
        {
            var root = Path.GetPathRoot(full);
            if (root is not { Length: 3 } || root[1] != ':') return full;
            var mapping = new StringBuilder(512);
            if (QueryDosDeviceW(root[..2], mapping, (uint)mapping.Capacity) == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 122)
                    throw new IOException("No se pudo resolver la unidad local.", new Win32Exception(error));
                mapping = new StringBuilder(32768);
                if (QueryDosDeviceW(root[..2], mapping, (uint)mapping.Capacity) == 0)
                    throw new IOException("No se pudo resolver la unidad local.", new Win32Exception(Marshal.GetLastWin32Error()));
            }
            var target = mapping.ToString();
            if (!target.StartsWith(DosPathPrefix, StringComparison.OrdinalIgnoreCase)) return full;
            var mappedFolder = target[DosPathPrefix.Length..];
            if (mappedFolder.Length < 3 || mappedFolder[1] != ':' || !Path.IsPathFullyQualified(mappedFolder))
                throw new IOException("La unidad asignada carece de una ruta local verificable.");
            var remainder = full[root.Length..];
            full = remainder.Length == 0 ? Path.GetFullPath(mappedFolder) : Path.GetFullPath(Path.Combine(mappedFolder, remainder));
        }
        throw new IOException("La unidad contiene demasiadas asignaciones encadenadas.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint QueryDosDeviceW(string device, StringBuilder target, uint capacity);
}
