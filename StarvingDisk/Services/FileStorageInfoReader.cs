using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public interface IFileStorageInfoReader
{
    FileStorageInfo Read(string path, long expectedLength);
}

/// <summary>Reads metadata only, without reading file content or following the final reparse point.</summary>
public sealed class FileStorageInfoReader : IFileStorageInfoReader
{
    public FileStorageInfo Read(string path, long expectedLength)
    {
        var full = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(path) || full.StartsWith(@"\\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0)
            return Unknown("Ruta no compatible con la medición local.");
        // Explicit extended path supports long Unicode paths without depending on process opt-in.
        using var handle = CreateFileW(@"\\?\" + full, 0x80, 7, IntPtr.Zero, 3,
            0x00200000 | 0x00100000, IntPtr.Zero); // READ_ATTRIBUTES, share R/W/delete, OPEN_EXISTING, OPEN_REPARSE_POINT/NO_RECALL
        if (handle.IsInvalid) return Unknown($"No se pudieron leer los metadatos (Windows {Marshal.GetLastWin32Error()}).");
        return Read(handle, expectedLength);
    }

    internal static FileStorageInfo Read(SafeFileHandle handle, long expectedLength)
    {
        if (!ReadAttributes(handle, 9, out var attributes, (uint)Marshal.SizeOf<AttributeInfo>()))
            return Unknown("No se pudieron verificar los atributos del archivo.");
        if ((attributes.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Directory)) != 0)
            return Unknown("Enlace, directorio o contenido no disponible localmente; medición omitida.");
        if (!ReadStandard(handle, 1, out var standard, (uint)Marshal.SizeOf<StandardInfo>()) ||
            standard.Directory != 0 || standard.DeletePending != 0 || standard.EndOfFile != expectedLength)
            return Unknown("El archivo cambió o sus metadatos no están disponibles; vuelve a analizar.");
        FileIdentity? identity = ReadIdentity(handle, 18, out var id, (uint)Marshal.SizeOf<IdentityInfo>())
            ? new FileIdentity(id.Volume, id.Low, id.High) : null;
        long? allocation = standard.AllocationSize >= 0 ? standard.AllocationSize : null;
        return new(identity, allocation, standard.NumberOfLinks,
            identity is null ? "El sistema de archivos no proporcionó una identidad persistente verificable." : null)
        {
            PathIdentity = identity is null && GetFileInformationByHandle(handle, out var legacy) &&
                (legacy.FileIndexHigh != 0 || legacy.FileIndexLow != 0)
                ? new FileIdentity(legacy.VolumeSerial, ((ulong)legacy.FileIndexHigh << 32) | legacy.FileIndexLow, 0)
                : null
        };
    }

    private static FileStorageInfo Unknown(string reason) => new(null, null, null, reason);

    public FileIdentity? ReadDirectoryIdentity(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(path) || full.StartsWith(@"\\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0) return null;
        bool mount;
        try { mount = (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0 && MountedVolumes.IsFolderMount(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        using var handle = CreateFileW(@"\\?\" + full, 0x80, 7, IntPtr.Zero, 3,
            mount ? 0x02000000u : 0x00200000u | 0x02000000u, IntPtr.Zero);
        return handle.IsInvalid ? null : ReadDirectoryIdentity(handle);
    }

    internal static FileIdentity? ReadDirectoryIdentity(SafeFileHandle handle)
    {
        if (!ReadAttributes(handle, 9, out var attributes, (uint)Marshal.SizeOf<AttributeInfo>()) ||
            (attributes.Attributes & FileAttributes.Directory) == 0 || (attributes.Attributes & FileAttributes.ReparsePoint) != 0) return null;
        return ReadIdentity(handle, 18, out var id, (uint)Marshal.SizeOf<IdentityInfo>()) ? new(id.Volume, id.Low, id.High) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IdentityInfo { public ulong Volume, Low, High; }
    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeInfo { public FileAttributes Attributes; public uint ReparseTag; }
    [StructLayout(LayoutKind.Sequential)]
    private struct LegacyInfo
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, ModifiedLow, ModifiedHigh;
        public uint VolumeSerial, SizeHigh, SizeLow, Links, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadIdentity(SafeFileHandle handle, int infoClass, out IdentityInfo info, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadStandard(SafeFileHandle handle, int infoClass, out StandardInfo info, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadAttributes(SafeFileHandle handle, int infoClass, out AttributeInfo info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out LegacyInfo info);
}
