using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace StarvingDisk.Services;

/// <summary>
/// Registra/desregistra el menú contextual del Explorador (usuario actual, sin admin).
/// </summary>
public static class ExplorerContextMenuService
{
    // Conservar los identificadores evita duplicar menús de una instalación anterior.
    private const string DirectoryKey = @"Software\Classes\Directory\shell\LimpiaDescargas";
    private const string DirectoryBgKey = @"Software\Classes\Directory\Background\shell\LimpiaDescargas";
    private const string DriveKey = @"Software\Classes\Drive\shell\LimpiaDescargas";

    public static bool IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DirectoryKey);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    public static void Register(string? exePath = null)
    {
        exePath ??= Environment.ProcessPath
                    ?? Process.GetCurrentProcess().MainModule?.FileName
                    ?? throw new InvalidOperationException("No se pudo resolver la ruta del ejecutable.");

        if (!File.Exists(exePath))
            throw new FileNotFoundException("Ejecutable no encontrado.", exePath);

        var command = $"\"{exePath}\" --scan \"%V\"";
        var icon = $"\"{exePath}\",0";

        const string title = "Organizar con StarvingDisk";
        WriteShellKey(DirectoryKey, title, command, icon);
        WriteShellKey(DirectoryBgKey, title, $"\"{exePath}\" --scan \"%V\"", icon);
        WriteShellKey(DriveKey, title, command, icon);

        NotifyShellChanged();
    }

    public static void Unregister()
    {
        TryDeleteKey(DirectoryKey);
        TryDeleteKey(DirectoryBgKey);
        TryDeleteKey(DriveKey);
        NotifyShellChanged();
    }

    private static void WriteShellKey(string keyPath, string title, string command, string icon)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath)
            ?? throw new InvalidOperationException($"No se pudo crear la clave {keyPath}");

        key.SetValue("", title);
        key.SetValue("Icon", icon);
        key.SetValue("Position", "Top");

        using var cmd = key.CreateSubKey("command")
            ?? throw new InvalidOperationException("No se pudo crear la subclave command");
        cmd.SetValue("", command);
    }

    private static void TryDeleteKey(string keyPath)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // ignore
        }
    }

    private static void NotifyShellChanged()
    {
        try
        {
            SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
        }
        catch
        {
            // ignore
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
