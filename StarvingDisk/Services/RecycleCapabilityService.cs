using System.IO;
using System.Runtime.InteropServices;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class RecycleCapabilityService
{
    public RecycleCapability Check(string path)
    {
        try
        {
            var root = new WindowsVolumeSpaceProbe().GetVolumeRoot(path);
            var driveType = WindowsVolumeSpaceProbe.GetDriveType(root);
            // On removable media require an existing local Windows bin in addition to the Shell check.
            if (driveType is not (DriveType.Fixed or DriveType.Removable) ||
                (driveType == DriveType.Removable && !Directory.Exists(Path.Combine(root, "$Recycle.Bin"))))
                return new(root, false, "La papelera de este tipo de unidad no está disponible en StarvingDisk. Usa «Mover a…» para trasladar el archivo a una carpeta de recuperación.");
            var info = new BinInfo { Size = (uint)Marshal.SizeOf<BinInfo>() };
            if (SHQueryRecycleBinW(root, ref info) != 0)
                return new(root, false, "Windows no permitió consultar la papelera de esta unidad. Usa «Mover a…» si quieres conservar el archivo en otra carpeta.");
            return new(root, true, "Papelera consultable; Windows debe confirmar el reciclaje de cada archivo.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            System.ComponentModel.Win32Exception or System.Security.SecurityException)
        { return new("", false, "No se pudo verificar la unidad y su papelera. No se enviará el archivo."); }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo { public uint Size; public long Bytes, Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHQueryRecycleBinW(string root, ref BinInfo info);
}
