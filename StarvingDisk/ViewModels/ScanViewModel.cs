using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class ScanViewModel : ObservableRecipient
{
    private readonly FileScanService _scanService;
    private readonly ClassificationService _classificationService;
    private readonly DuplicateDetectionService _duplicateService;
    private readonly CrossFolderDuplicateService _crossFolderService;
    private readonly InstalledSoftwareService _installedSoftwareService;
    private readonly LocalOcrService _ocrService;
    private readonly ProtectionService _protectionService;
    private readonly SettingsStore _settingsStore;
    private readonly FilePreferenceStore _filePreferences;
    private readonly ProjectStore _projects;

    private CancellationTokenSource? _scanCts;
    private ScanPauseController? _pauseController;

    [ObservableProperty]
    private bool _includeSubfolders;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private bool _canPause;

    [ObservableProperty]
    private ScanResult? _lastResult;

    public ObservableCollection<FolderUsageViewModel> LargestFolders { get; } = [];
    public string PauseButtonText => IsPaused ? "Continuar" : "Pausar";
    public string ScanScopeHint => IncludeSubfolders
        ? "Analiza hasta 50 000 archivos, 10 000 carpetas y 2 minutos activos"
        : "Primer nivel · organización con vista previa";
    public string CoverageText => LastResult is not { } result ? string.Empty
        : $"{(result.IncludesSubfolders ? "Incluye subcarpetas" : "Primer nivel")} · {result.TotalFiles} archivos · {result.VisitedDirectories} carpetas leídas · " +
          $"{ClassificationService.FormatBytes(result.TotalBytes)} lógicos por ruta · {(result.IsPartial ? "cobertura parcial" : "alcance completado")}";
    public string StorageMeasurementText => LastResult?.StorageSummary is not { } summary
        ? "Medición de identidad y asignación no disponible."
        : (summary.DistinctLogicalBytes is { } logical
            ? $"{ClassificationService.FormatBytes(logical)} lógicos sin repetir identidades · "
            : $"Identidad no disponible en {summary.IdentityUnavailableCount} rutas; no hay total sin repeticiones verificable · ") +
          (summary.AllocatedBytes is { } allocated
            ? $"{ClassificationService.FormatBytes(allocated)} de asignación informada por Windows · "
            : "Asignación total no disponible · ") +
          $"{summary.SharedPathCount} rutas comparten identidad con otra del inventario. No es espacio recuperable ni ocupación completa del volumen.";
    public string OmissionText => LastResult is not { } result ? string.Empty
        : $"{result.ProtectedSkippedCount} rutas protegidas omitidas · {result.UnreadableCount} inaccesibles · {result.DepthLimitedCount} por profundidad" +
          (result.MountedVolumesSkippedCount > 0 ? $" · {result.MountedVolumesSkippedCount} volúmenes montados para analizar por separado" : "") +
          (result.StopReason is null ? "" : $" · {result.StopReason}");
    public string IssueDetailsText => LastResult is not { } result ? "Rutas omitidas"
        : $"Rutas omitidas · {result.Issues.Count} de {result.TotalIssueCount} incidencias";
    public string VolumeText => LastResult?.VolumeTotalBytes is not { } capacity ? "Información de volumen no disponible"
        : $"Disco: {ClassificationService.FormatBytes(LastResult.VolumeUsedBytes ?? 0)} ocupados de {ClassificationService.FormatBytes(capacity)} · " +
          $"{ClassificationService.FormatBytes(LastResult.VolumeAvailableBytes ?? 0)} disponibles. El tamaño analizado no representa todo lo ocupado.";

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        WatchEnabled = false;
        OnPropertyChanged(nameof(ScanScopeHint));
    }
    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PauseButtonText));
    partial void OnLastResultChanged(ScanResult? value)
    {
        LargestFolders.Clear();
        if (value is not null)
            foreach (var folder in value.FolderUsages.Take(12))
                LargestFolders.Add(new FolderUsageViewModel(folder, value.TotalBytes));
        OnPropertyChanged(nameof(CoverageText));
        OnPropertyChanged(nameof(OmissionText));
        OnPropertyChanged(nameof(IssueDetailsText));
        OnPropertyChanged(nameof(VolumeText));
        OnPropertyChanged(nameof(StorageMeasurementText));
        OnPropertyChanged(nameof(DuplicateStatusText));
    }

    [RelayCommand]
    private async Task AnalyzeSystemDriveAsync()
    {
        if (IsBusy) return;
        IncludeSubfolders = true;
        SelectFolder(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!);
        await ScanAsync();
    }

    [RelayCommand]
    private async Task AnalyzeFolderAsync(string path)
    {
        if (IsBusy || !Directory.Exists(path)) return;
        IncludeSubfolders = false;
        SelectFolder(path);
        await ScanAsync();
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (!CanPause || _pauseController is null) return;
        if (IsPaused) _pauseController.Resume(); else _pauseController.Pause();
        IsPaused = _pauseController.IsPaused;
        BusyText = IsPaused ? "Análisis pausado · Continuar o Cancelar" : "Continuando análisis…";
    }

    [ObservableProperty]
    private string _folderPath = string.Empty;

    [ObservableProperty]
    private string _folderDisplayName = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = string.Empty;

    [ObservableProperty]
    private string _busyTrustText = "Solo lectura · no se modifica nada · 100% local";

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private bool _isProgressIndeterminate = true;

    [ObservableProperty]
    private bool _isQuickDownloads;

    [ObservableProperty]
    private bool _isQuickDocuments;

    [ObservableProperty]
    private bool _isQuickDesktop;

    public ScanViewModel(
        FileScanService scanService,
        ClassificationService classificationService,
        DuplicateDetectionService duplicateService,
        CrossFolderDuplicateService crossFolderService,
        InstalledSoftwareService installedSoftwareService,
        LocalOcrService ocrService,
        ProtectionService protectionService,
        SettingsStore settingsStore,
        FilePreferenceStore? filePreferences = null,
        ProjectStore? projects = null,
        DriveDiscoveryService? driveDiscovery = null,
        FolderActivityMonitor? activityMonitor = null)
    {
        _scanService = scanService;
        _classificationService = classificationService;
        _duplicateService = duplicateService;
        _crossFolderService = crossFolderService;
        _installedSoftwareService = installedSoftwareService;
        _ocrService = ocrService;
        _protectionService = protectionService;
        _settingsStore = settingsStore;
        _filePreferences = filePreferences ?? new FilePreferenceStore();
        _projects = projects ?? new ProjectStore();
        _driveDiscovery = driveDiscovery ?? new DriveDiscoveryService();
        _activityMonitor = activityMonitor ?? new FolderActivityMonitor();
    }

    partial void OnFolderPathChanged(string value)
    {
        WatchEnabled = false;
        LastResult = null;
        DuplicateReport = null;
        RefreshQuickFolderFlags(value);
        FolderDisplayName = GetFolderDisplayName(value);
        WeakReferenceMessenger.Default.Send(new FolderChangedMessage(value, FolderDisplayName));
    }

    public void SelectFolder(string folder, string? statusOverride = null)
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Esa carpeta no existe o no es accesible."));
            return;
        }

        string full;
        try { full = LocalVolumeAliases.Resolve(folder); }
        catch (IOException)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("No se pudo resolver la unidad seleccionada."));
            return;
        }
        // Explicit selection resets the inventory even when choosing the same path again.
        WatchEnabled = false;
        LastResult = null;
        DuplicateReport = null;
        FolderPath = full;
        
        WeakReferenceMessenger.Default.Send(new FolderSelectedMessage(full, statusOverride));
    }

    [RelayCommand]
    private void UseDownloadsFolder() =>
        SelectFolder(GetDefaultDownloadsPath(), "Descargas lista · Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");

    [RelayCommand]
    private void UseDocumentsFolder() =>
        SelectFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Documentos listos · Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");

    [RelayCommand]
    private void UseDesktopFolder() =>
        SelectFolder(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Escritorio listo · Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");

    private void RefreshQuickFolderFlags(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                IsQuickDownloads = IsQuickDocuments = IsQuickDesktop = false;
                return;
            }

            var full = Path.GetFullPath(path);
            IsQuickDownloads = PathsEqual(full, GetDefaultDownloadsPath());
            IsQuickDocuments = PathsEqual(full, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            IsQuickDesktop = PathsEqual(full, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        }
        catch
        {
            IsQuickDownloads = IsQuickDocuments = IsQuickDesktop = false;
        }
    }

    public static string GetFolderDisplayName(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private static string GetDefaultDownloadsPath()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            return string.Equals(
                LocalVolumeAliases.Resolve(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                LocalVolumeAliases.Resolve(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private bool CanScan() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanScan))]
    public async Task ScanAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(FolderPath) || !Directory.Exists(FolderPath))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Ruta inválida. Elige una carpeta con Examinar…"));
            return;
        }

        var settings = _settingsStore.Load();

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var token = _scanCts.Token;
        using var pauseController = new ScanPauseController();
        _pauseController = pauseController;
        var includeSubfolders = IncludeSubfolders;
        var scanPath = FolderPath;
        var activityCheckpoint = BeginActivityScan();
        var activityComplete = false;

        try
        {
            IsBusy = true;
            var decisions = _filePreferences.Load();
            var projectCatalog = _projects.Load();
            LastResult = null;
            DuplicateReport = null;
            IsPaused = false;
            CanPause = true;
            ScanCommand.NotifyCanExecuteChanged();
            IsProgressIndeterminate = true;
            BusyTrustText = "Solo lectura · no se mueve ni borra nada · 100% local";
            BusyText = $"Analizando «{FolderDisplayName}»…";
            WeakReferenceMessenger.Default.Send(new ScanStartedMessage(FolderPath, FolderDisplayName));

            var progress = new Progress<string>(name =>
            {
                if (CanPause && !IsPaused) BusyText = name;
            });
            var result = await _scanService.ScanAsync(scanPath, progress, token,
                new ScanOptions { IncludeSubfolders = includeSubfolders }, pauseController);
            CanPause = false;
            IsPaused = false;

            BusyText = "Clasificando · PDF, Word, Apps, Imágenes…";
            var mutable = result.Files.ToList();
            await Task.Run(() =>
            {
                _protectionService.Apply(mutable, settings, token);
                FileDecisionService.Apply(mutable, decisions, token);
                _classificationService.Classify(mutable, settings.Rules, token);
                FileDecisionService.Apply(mutable, decisions, token);
                ProjectStore.Apply(mutable, projectCatalog, token);
            }, token);

            if (includeSubfolders)
            {
                foreach (var file in mutable) file.IsSafeSuggestion = false;
                token.ThrowIfCancellationRequested();
                LastResult = result;
                WeakReferenceMessenger.Default.Send(new ScanCompletedMessage(mutable, result));
                activityComplete = !result.IsPartial;
                return;
            }

            BusyText = "Buscando duplicados en la carpeta…";
            var dupProgress = new Progress<string>(name =>
            {
                if (name.StartsWith("Hash:", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Cross", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("OCR", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Indexando", StringComparison.OrdinalIgnoreCase))
                    BusyText = name;
            });
            var duplicateReport = await _duplicateService.DetectAsync(mutable, dupProgress, token);

            if (settings.DetectInstalledSoftware)
            {
                BusyText = "Detectando instaladores ya instalados…";
                await Task.Run(() => _installedSoftwareService.ApplyToInstallers(mutable), token);
            }

            if (settings.DetectCrossFolderDuplicates)
            {
                BusyText = "Comparando copias en otras carpetas… · local";
                var roots = CrossFolderDuplicateService.DefaultSearchRoots(scanPath);
                duplicateReport.Merge(await _crossFolderService.DetectAsync(mutable, roots, dupProgress, token));
            }

            if (settings.EnableOcrHints)
            {
                BusyText = "OCR local en capturas… · nada sale del PC";
                try
                {
                    await _ocrService.ApplyHintsAsync(mutable, dupProgress, token);
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            BusyText = "Aplicando protecciones (recientes · lista blanca)…";
            await Task.Run(() => _protectionService.Apply(mutable, settings, token), token);
            FileDecisionService.Apply(mutable, decisions, token);
            ProjectStore.Apply(mutable, projectCatalog, token);

            BusyText = "Listo para organizar · preparando resumen…";
            token.ThrowIfCancellationRequested();
            DuplicateReport = duplicateReport;
            LastResult = result;
            WeakReferenceMessenger.Default.Send(new ScanCompletedMessage(mutable, result));
            activityComplete = !result.IsPartial;
        }
        catch (OperationCanceledException)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Escaneo cancelado · nada se ha modificado · 100% local. Vuelve a intentarlo (Ctrl+E)."));
        }
        catch (Exception ex)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage($"No se pudo completar el escaneo: {ex.Message}"));
        }
        finally
        {
            CompleteActivityScan(activityCheckpoint, activityComplete);
            _pauseController = null;
            CanPause = false;
            IsPaused = false;
            BusyText = string.Empty;
            IsBusy = false;
            ScanCommand.NotifyCanExecuteChanged();
            _scanCts?.Dispose();
            _scanCts = null;
        }
    }

    [RelayCommand]
    private void StopScan()
    {
        _scanCts?.Cancel();
    }
}

public record FolderChangedMessage(string FolderPath, string FolderDisplayName);
public record FolderSelectedMessage(string FolderPath, string? StatusOverride);
public record ScanStartedMessage(string FolderPath, string FolderDisplayName);
public record ScanCompletedMessage(List<FileItem> Files, ScanResult Result);
