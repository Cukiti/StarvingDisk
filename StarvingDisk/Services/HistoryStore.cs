using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _filePath;
    private const int MaxEntries = 50;
    public string? ReadError { get; private set; }

    public HistoryStore()
        : this(Path.Combine(AppDataPaths.DirectoryPath, "history.json"))
    {
    }

    public HistoryStore(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
    }

    public IReadOnlyList<CleanupSession> Load()
    {
        ReadError = null;
        try
        {
            return LoadStrict();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            ReadError = "No se pudo leer el historial. Se conserva el archivo existente; no se reemplazará por un historial vacío.";
            return [];
        }
    }

    private List<CleanupSession> LoadStrict()
    {
        if (!File.Exists(_filePath)) return [];
        if (new FileInfo(_filePath).Length > 16 * 1024 * 1024)
            throw new InvalidDataException("El historial supera el límite de lectura.");
        var list = JsonSerializer.Deserialize<List<CleanupSession>>(File.ReadAllText(_filePath), JsonOptions);
        if (list is null || list.Any(item => item is null)) throw new InvalidDataException("Historial incompleto.");
        return list;
    }

    public void Add(CleanupSession session)
    {
        using var writeLock = AtomicJsonFile.AcquireLock(_filePath + ".lock");
        var list = LoadStrict();
        list.Insert(0, session);
        if (list.Count > MaxEntries)
            list = list.Take(MaxEntries).ToList();

        AtomicJsonFile.Write(_filePath, list, JsonOptions, maxBytes: 16 * 1024 * 1024);
    }

    public void Clear()
    {
        using var writeLock = AtomicJsonFile.AcquireLock(_filePath + ".lock");
        LoadStrict(); // Never discard a damaged record merely because it looked empty in the UI.
        AtomicJsonFile.Write(_filePath, Array.Empty<CleanupSession>(), JsonOptions, keepBackup: false);
        if (File.Exists(_filePath + ".bak")) File.Delete(_filePath + ".bak");
    }
}
