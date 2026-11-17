using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>Decisiones por ruta, separadas de los ajustes para evitar que guardados antiguos las reemplacen.</summary>
public sealed class FilePreferenceStore
{
    private static readonly object Sync = new();
    private readonly string _filePath;
    public FilePreferenceStore() : this(Path.Combine(AppDataPaths.DirectoryPath, "file-preferences.json")) { }
    public FilePreferenceStore(string filePath) => _filePath = Path.GetFullPath(filePath);

    public IReadOnlyDictionary<string, FileDecision> Load()
    {
        lock (Sync) return LoadCore();
    }

    private Dictionary<string, FileDecision> LoadCore()
    {
        try
        {
            string json;
            try { json = File.ReadAllText(_filePath); }
            catch (FileNotFoundException) { return new(StringComparer.OrdinalIgnoreCase); }
            catch (DirectoryNotFoundException) { return new(StringComparer.OrdinalIgnoreCase); }
            var values = JsonSerializer.Deserialize<Dictionary<string, FileDecision>>(json)
                ?? throw new InvalidDataException("Registro de decisiones vacío.");
            var normalized = new Dictionary<string, FileDecision>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, decision) in values)
            {
                if (!Path.IsPathFullyQualified(path) || !Enum.IsDefined(decision))
                    throw new InvalidDataException("Decisión o ruta no válida.");
                normalized[Path.GetFullPath(path)] = decision;
            }
            return normalized;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            throw new InvalidOperationException("No se pueden leer tus decisiones guardadas. No se aplicarán cambios a archivos.", ex);
        }
    }

    public void Set(string path, FileDecision decision)
    {
        if (!Path.IsPathFullyQualified(path) || !Enum.IsDefined(decision))
            throw new ArgumentException("Ruta o decisión no válida.");
        lock (Sync)
        {
            var values = LoadCore();
            var full = Path.GetFullPath(path);
            if (decision == FileDecision.None) values.Remove(full); else values[full] = decision;
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temporary, _filePath, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
