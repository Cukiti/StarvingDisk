using System.Drawing;
using System.IO;
using System.Reflection;

namespace StarvingDisk.Services;

public static class AppIcon
{
    private static Icon? _cached;

    public static Icon GetIcon()
    {
        if (_cached is not null)
            return _cached;

        try
        {
            // 1) Junto al exe
            var baseDir = AppContext.BaseDirectory;
            var filePath = Path.Combine(baseDir, "Assets", "app.ico");
            if (File.Exists(filePath))
            {
                _cached = new Icon(filePath);
                return _cached;
            }

            // 2) Recurso embebido
            var asm = Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
            if (name is not null)
            {
                using var stream = asm.GetManifestResourceStream(name);
                if (stream is not null)
                {
                    _cached = new Icon(stream);
                    return _cached;
                }
            }
        }
        catch
        {
            // fallback
        }

        _cached = SystemIcons.Application;
        return _cached;
    }
}
