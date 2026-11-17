using System.IO;

namespace StarvingDisk.Services;

public sealed class StartupArgs
{
    public bool StartMinimized { get; init; }
    public bool RegisterContextMenu { get; init; }
    public bool UnregisterContextMenu { get; init; }
    public string? ScanFolder { get; init; }
    public bool Quiet { get; init; }

    public static StartupArgs Parse(string[] args)
    {
        var startMinimized = false;
        var register = false;
        var unregister = false;
        var quiet = false;
        string? scan = null;

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("-m", StringComparison.OrdinalIgnoreCase))
            {
                startMinimized = true;
            }
            else if (a.Equals("--register-context-menu", StringComparison.OrdinalIgnoreCase))
            {
                register = true;
            }
            else if (a.Equals("--unregister-context-menu", StringComparison.OrdinalIgnoreCase))
            {
                unregister = true;
            }
            else if (a.Equals("--quiet", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("-q", StringComparison.OrdinalIgnoreCase))
            {
                quiet = true;
            }
            else if (a.Equals("--scan", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                scan = args[++i].Trim('"');
            }
            else if (Directory.Exists(a.Trim('"')))
            {
                // Arrastre de carpeta o ruta suelta
                scan = a.Trim('"');
            }
        }

        return new StartupArgs
        {
            StartMinimized = startMinimized,
            RegisterContextMenu = register,
            UnregisterContextMenu = unregister,
            ScanFolder = scan,
            Quiet = quiet
        };
    }
}
