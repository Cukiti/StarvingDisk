using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

internal static class VerifiedLocalMove
{
    private const uint DeleteAccess = 0x00010000;
    private const uint ReadAttributes = 0x80;
    private const uint GenericRead = 0x80000000;
    private const uint OpenExisting = 3;
    private const uint NoRecall = 0x00100000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint OpenDirectory = 0x02000000;
    private const int FileRenameInfo = 3;

    internal static void Move(string source, string destination, OperationFileSnapshot reviewed, string? hash, Action verifyPolicy)
    {
        if (reviewed.Identity is not { } identity)
            throw new IOException("Windows no proporcionó una identidad verificable para mover el archivo.");

        // Hold DELETE access on the exact file. Sharing reads alone prevents a competing writer or rename.
        var access = DeleteAccess | (hash is null ? ReadAttributes : GenericRead);
        using var file = CreateFileW(@"\\?\" + source, access, (uint)FileShare.Read, IntPtr.Zero,
            OpenExisting, NoRecall | OpenReparsePoint, IntPtr.Zero);
        if (file.IsInvalid) throw NativeError("No se pudo abrir el archivo para moverlo.");
        var current = FileStorageInfoReader.Read(file, reviewed.SizeBytes);
        if ((current.Identity ?? current.PathIdentity) != identity || current.LinkCount != 1 ||
            File.GetCreationTimeUtc(file) != reviewed.CreatedUtc || File.GetLastWriteTimeUtc(file) != reviewed.ModifiedUtc ||
            (File.GetAttributes(file) & (FileAttributes.System | FileAttributes.ReadOnly)) != 0)
            throw new IOException("El archivo cambió después de la comprobación. Vuelve a analizar antes de moverlo.");

        using var content = hash is null ? null : new FileStream(file, FileAccess.Read);
        if (content is not null && !string.Equals(Convert.ToHexString(SHA256.HashData(content)), hash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("El contenido cambió después de la comprobación. Vuelve a analizar antes de moverlo.");

        var directory = Path.GetDirectoryName(destination) ?? throw new IOException("Falta la carpeta de destino.");
        // An ordinary reparse point is opened itself. A registered folder mount needs its volume root.
        var directoryFlags = OpenDirectory | NoRecall;
        if (!MountedVolumes.IsFolderMount(directory)) directoryFlags |= OpenReparsePoint;
        using var target = CreateFileW(@"\\?\" + directory, ReadAttributes,
            (uint)FileShare.ReadWrite, IntPtr.Zero, OpenExisting, directoryFlags, IntPtr.Zero);
        if (target.IsInvalid) throw NativeError("No se pudo abrir la carpeta de destino.");
        const FileAttributes directoryMask = FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline;
        if ((File.GetAttributes(target) & directoryMask) != FileAttributes.Directory)
            throw new IOException("La carpeta de destino cambió o es una redirección. Vuelve a revisar el movimiento.");

        verifyPolicy();
        var reader = new FileStorageInfoReader();
        var currentPath = reader.Read(source, reviewed.SizeBytes);
        if ((currentPath.Identity ?? currentPath.PathIdentity) != identity || currentPath.LinkCount != 1)
            throw new IOException("La ruta ya no corresponde al archivo revisado.");
        if (FileStorageInfoReader.ReadDirectoryIdentity(target) != reader.ReadDirectoryIdentity(directory))
            throw new IOException("La ruta ya no corresponde a la carpeta de destino.");

        var name = @"\\?\" + destination;
        var nameLength = Encoding.Unicode.GetByteCount(name);
        var offset = (int)Marshal.OffsetOf<RenameInfo>(nameof(RenameInfo.FirstCharacter));
        var buffer = new byte[Math.Max(Marshal.SizeOf<RenameInfo>(), offset + nameLength + sizeof(char))];
        // Zero options keep ReplaceIfExists false. A file that appears at the destination wins.
        var info = new RenameInfo { NameBytes = (uint)nameLength };
        MemoryMarshal.Write(buffer, in info);
        Encoding.Unicode.GetBytes(name, buffer.AsSpan(offset));
        if (!SetFileInformationByHandle(file, FileRenameInfo, buffer, (uint)buffer.Length))
            throw NativeError("Windows rechazó el movimiento dentro de la unidad.");
    }

    private static IOException NativeError(string message) => new(message, new Win32Exception(Marshal.GetLastWin32Error()));

    [StructLayout(LayoutKind.Sequential)]
    private struct RenameInfo
    {
        public uint Options;
        public IntPtr RootDirectory;
        public uint NameBytes;
        public ushort FirstCharacter;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, byte[] info, uint size);
}
