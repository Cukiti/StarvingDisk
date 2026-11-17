using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _filePath;
    internal const long MaxBytes = 1024 * 1024;
    public string? ReadError { get; private set; }

    public SettingsStore()
        : this(Path.Combine(AppDataPaths.DirectoryPath, "settings.json"))
    {
    }

    public SettingsStore(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
    }

    public string FilePath => _filePath;

    public AppSettings Load()
    {
        ReadError = null;
        try
        {
            return ReadStrict();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            ReadError = "Ajustes ilegibles: guardar y modificar archivos queda bloqueado. Revisa el archivo indicado.";
            return CreateDefaults();
        }
    }

    public void Save(AppSettings settings)
    {
        EnsureRecoveryRestartNotRequired();
        using var held = AcquireWriteLock();
        ReadStrict(); // Never replace an unreadable existing file with UI defaults.
        Write(settings);
    }

    /// <summary>Read, edit only owned fields, and atomically commit under the same cross-process lock.</summary>
    public AppSettings Update(Action<AppSettings> edit)
    {
        EnsureRecoveryRestartNotRequired();
        using var held = AcquireWriteLock();
        var settings = ReadStrict();
        edit(settings);
        Write(settings);
        return settings;
    }

    private FileStream AcquireWriteLock()
    {
        RejectLink(_filePath + ".lock");
        return AtomicJsonFile.AcquireLock(_filePath + ".lock");
    }

    private void Write(AppSettings settings)
    {
        EnsureRecoveryRestartNotRequired();
        Validate(settings);
        RejectLink(_filePath); RejectLink(_filePath + ".bak");
        AtomicJsonFile.Write(_filePath, settings, JsonOptions, maxBytes: MaxBytes);
        ReadError = null;
    }

    private AppSettings ReadStrict()
    {
        RejectLink(_filePath);
        try
        {
            using var input = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxBytes) throw new InvalidDataException("Los ajustes superan el límite de 1 MiB.");
            var settings = JsonSerializer.Deserialize<AppSettings>(input, JsonOptions);
            Validate(settings);
            return settings!;
        }
        catch (FileNotFoundException)
        {
            RejectLink(_filePath + ".bak");
            if (File.Exists(_filePath + ".bak")) throw new InvalidDataException("Faltan los ajustes principales y existe un respaldo que debe revisarse.");
            return CreateDefaults();
        }
        catch (DirectoryNotFoundException) { return CreateDefaults(); }
    }

    private static void Validate(AppSettings? settings)
    {
        if (settings is null || settings.Rules is null || settings.WhitelistPatterns is null ||
            settings.Rules.Any(rule => rule is null || rule.Name is null || rule.Pattern is null) ||
            settings.WhitelistPatterns.Any(pattern => pattern is null) || settings.ProtectRecentDays is < 0 or > 365)
            throw new InvalidDataException("Ajustes o protecciones incompletos o fuera de límites.");
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("No se admiten enlaces o directorios como archivo de ajustes.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    /// <summary>No sustituir preferencias ilegibles por valores predeterminados al modificar archivos.</summary>
    public AppSettings LoadForAction()
    {
        if (RecoveryRequiresRestart)
            throw new InvalidOperationException("Reinicia StarvingDisk antes de modificar archivos después de recuperar ajustes.");
        try
        {
            return ReadStrict();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidOperationException("No se pueden verificar tus protecciones. Revisa los ajustes antes de continuar.", ex);
        }
    }

    public static AppSettings CreateDefaults() => new()
    {
        MinimizeToTray = true,
        CloseToTray = true,
        WeeklyReminderEnabled = true,
        ProtectRecentDays = 3,
        PreferSummaryView = true,
        WatchFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads"),
        Rules = CreateDefaultRules()
    };

    public static List<CustomRule> CreateDefaultRules() =>
    [
        new CustomRule
        {
            Name = "Facturas PDF",
            Pattern = "*factura*",
            Extension = ".pdf",
            Action = SuggestedAction.MoveToCustom,
            DestinationPath = @"{Documents}\Facturas",
            Category = FileCategory.Documents,
            IsSafe = true,
            Priority = 10
        },
        new CustomRule
        {
            Name = "Invoices PDF",
            Pattern = "*invoice*",
            Extension = ".pdf",
            Action = SuggestedAction.MoveToCustom,
            DestinationPath = @"{Documents}\Facturas",
            Category = FileCategory.Documents,
            IsSafe = true,
            Priority = 11
        },
        new CustomRule
        {
            Name = "CV / Resume",
            Pattern = "*cv*",
            Extension = ".pdf",
            Action = SuggestedAction.MoveToCustom,
            DestinationPath = @"{Documents}\CV",
            Category = FileCategory.Documents,
            IsSafe = true,
            Priority = 20
        },
        new CustomRule
        {
            Name = "Capturas de pantalla",
            Pattern = "Screenshot*",
            Action = SuggestedAction.MoveToImages,
            Category = FileCategory.Images,
            IsSafe = true,
            Priority = 30
        },
        new CustomRule
        {
            Name = "Instaladores viejos",
            Pattern = "*setup*",
            Extension = ".exe",
            MinAgeDays = 30,
            Action = SuggestedAction.Trash,
            Category = FileCategory.Installers,
            IsSafe = false,
            Priority = 40
        },
        new CustomRule
        {
            Name = "Instaladores MSI viejos",
            Pattern = "*",
            Extension = ".msi",
            MinAgeDays = 30,
            Action = SuggestedAction.Trash,
            Category = FileCategory.Installers,
            IsSafe = false,
            Priority = 41
        }
    ];
}
