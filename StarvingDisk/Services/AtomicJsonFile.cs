using System.IO;
using System.Text.Json;

namespace StarvingDisk.Services;

/// <summary>Write and flush a sibling file before replacement; preserve the previous version as .bak.</summary>
public static class AtomicJsonFile
{
    public static void Write<T>(string path, T value, JsonSerializerOptions? options = null, bool keepBackup = true,
        long maxBytes = long.MaxValue)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        var temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, value, options);
                if (stream.Length > maxBytes) throw new InvalidDataException("El registro supera el tamaño admitido; no se reemplazó la versión anterior.");
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(full)) File.Replace(temporary, full, keepBackup ? full + ".bak" : null);
            else File.Move(temporary, full); // No overwrite on a concurrent first creation.
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static FileStream AcquireLock(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
}
