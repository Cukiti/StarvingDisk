using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

internal static class LocalFileDeletion
{
    private const uint GenericRead = 0x80000000;
    private const uint DeleteAccess = 0x00010000;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePointAndNoRecall = 0x00300000;
    private const int FileBasicInfo = 0;
    private const int FileDispositionInfo = 4;

    public static void Delete(FileItem reviewed, Action verifyPolicy)
    {
        var fullPath = reviewed.FullPath;
        if ((reviewed.StorageInfo?.Identity ?? reviewed.StorageInfo?.PathIdentity) is not { } expected)
            throw new IOException("Windows no proporcionó una identidad verificable. No se eliminó el archivo.");
        using (var handle = CreateFileW(@"\\?\" + fullPath, GenericRead | DeleteAccess, (uint)FileShare.Read,
                   IntPtr.Zero, OpenExisting, OpenReparsePointAndNoRecall, IntPtr.Zero))
        {
            if (handle.IsInvalid)
                throw Error("No se pudo abrir el archivo para eliminarlo");
            var storage = FileStorageInfoReader.Read(handle, reviewed.SizeBytes);
            if ((storage.Identity ?? storage.PathIdentity) != expected || storage.LinkCount != 1 ||
                !GetFileInformationByHandleEx(handle, FileBasicInfo, out var info, (uint)Marshal.SizeOf<BasicInfo>()) ||
                info.Created != reviewed.CreatedUtc.ToFileTimeUtc() || info.Modified != reviewed.ModifiedUtc.ToFileTimeUtc() ||
                (info.Attributes & (FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("El archivo cambió o su identidad o atributos impiden verificar el borrado.");
            if (reviewed.Hash is not null)
            {
                using var stream = new FileStream(handle, FileAccess.Read);
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), reviewed.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("El contenido cambió después de la revisión.");
                MarkForDeletion(handle);
            }
            else MarkForDeletion(handle);
        }

        try
        {
            File.GetAttributes(fullPath);
            throw new IOException("Windows no confirmó la ausencia del archivo. Revisa su ubicación.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        void MarkForDeletion(SafeFileHandle handle)
        {
            verifyPolicy();
            var current = new FileStorageInfoReader().Read(fullPath, reviewed.SizeBytes);
            if ((current.Identity ?? current.PathIdentity) != expected || current.LinkCount != 1)
                throw new IOException("La ruta ya no corresponde al archivo revisado.");
            byte deleteFile = 1;
            if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref deleteFile, 1))
                throw Error("Windows rechazó la eliminación permanente");
        }
    }

    private static IOException Error(string message) => new(message + ".", new Win32Exception(Marshal.GetLastWin32Error()));

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long Created, Accessed, Modified, Changed;
        public FileAttributes Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out BasicInfo info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref byte info, uint size);
}
