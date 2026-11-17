using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace StarvingDisk.Services;

/// <summary>
/// Inicio con Windows vía HKCU\...\Run (sin admin).
/// </summary>
public static class StartupWithWindowsService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Identificador histórico para reconocer y actualizar el inicio ya configurado.
    private const string ValueName = "LimpiaDescargas";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled)
            Enable();
        else
            Disable();
    }

    public static void Enable(string? exePath = null)
    {
        exePath ??= ResolveExePath();
        if (!File.Exists(exePath))
            throw new FileNotFoundException("No se encontró StarvingDisk.exe", exePath);

        // Minimizado a bandeja al arrancar Windows
        var command = $"\"{exePath}\" --minimized";

        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath)
            ?? throw new InvalidOperationException("No se pudo abrir la clave Run.");

        key.SetValue(ValueName, command);
    }

    public static void Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // ignore
        }
    }

    private static string ResolveExePath()
    {
        var path = Environment.ProcessPath
                   ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("No se pudo resolver la ruta del ejecutable.");
        return path;
    }
}
