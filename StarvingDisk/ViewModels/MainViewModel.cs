using StarvingDisk.Messages;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.Views;
using Microsoft.Win32;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

using CommunityToolkit.Mvvm.Messaging;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel : ObservableObject, IRecipient<StatusMessage>, IRecipient<ProbeRequestedMessage>, IRecipient<FolderChangedMessage>, IRecipient<FolderSelectedMessage>, IRecipient<ScanStartedMessage>, IRecipient<ScanCompletedMessage>
{
                private readonly SettingsStore _settingsStore;
    private readonly FilePreferenceStore _filePreferences;
    private readonly ImpactPreviewService _impactService;
    private readonly DocumentOrganizerService _documentOrganizer;
    private readonly HistoryStore _historyStore;
    private readonly FileActionService _actionService;
        private readonly ReminderService _reminderService;
    private AppSettings _settings;
    
    private List<FileItemViewModel> _allItems = [];
    private Action<string>? _trayTooltip;

    public ObservableCollection<FileItemViewModel> Files { get; } = [];
    private static readonly ReviewFilterOption[] ReviewFilterChoices =
    [
        new("Todos los niveles", null),
        new("Revisar después", null, FileDecision.ReviewLater),
        new("0 · Conservar / protegidos", ReviewPriority.Keep),
        new("25 · Probablemente importante", ReviewPriority.ProbablyImportant),
        new("50 · No está claro", ReviewPriority.Uncertain),
        new("75 · Probablemente prescindible", ReviewPriority.ProbablyDisposable),
        new("100 · Descartable confirmado", ReviewPriority.ConfirmedDisposable)
    ];
    public IReadOnlyList<ReviewFilterOption> ReviewFilters => ReviewFilterChoices;
    [ObservableProperty]
    private ReviewFilterOption _selectedReviewFilter = ReviewFilterChoices[0];
    public string FilesDisplayText => $"{Files.Count} {(Files.Count == 1 ? "visible" : "visibles")} de {MatchingFilesCount} coincidencias · {_allItems.Count} analizados";
    public string PrimaryActionText => ScanVM.LastResult?.IncludesSubfolders == true ? "Ver archivos analizados" : ScanVM.IncludeSubfolders ? "Analizar inventario" : "Organizar carpeta";
    public ObservableCollection<CategoryCountViewModel> Categories { get; } = [];
    public ObservableCollection<SummaryCardViewModel> SummaryCards { get; } = [];

    public SettingsStore SettingsStore => _settingsStore;
    public AppSettings Settings => _settings;


    [ObservableProperty]
    private FileCategory _selectedCategory = FileCategory.All;

    [ObservableProperty]
    private string _activeSection = "Overview";

    [ObservableProperty]
    private int _documentsCount;

    [ObservableProperty]
    private int _mediaCount;

    [ObservableProperty]
    private int _installersCount;

    [ObservableProperty]
    private int _archivesCount;

    [ObservableProperty]
    private int _organizableTotalCount;

    [ObservableProperty]
    private string _heroHeadline = "Elige una carpeta para analizar";

    [ObservableProperty]
    private string _heroSpaceSummary = "Análisis local con vista previa antes de cualquier cambio";

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private string _selectedSizeText = "0 B";

    

    
    
    [ObservableProperty]
    private string _lastResultText = string.Empty;

    [ObservableProperty]
    private bool _hasVisibleFiles;

    public SettingsViewModel SettingsVM { get; }
    public ScanViewModel ScanVM { get; }
    public ApplicationsViewModel ApplicationsVM { get; } = new();

    [ObservableProperty]
    private string _statusText =
        "Bienvenido · elige Documentos o Descargas · Escanear → Organizar (Ctrl+O) · vista previa · 100% local.";

    [ObservableProperty]
    private string _summaryText = "Listo · escanea y organiza";

    [ObservableProperty]
    private bool _hasScanResults;

    [ObservableProperty]
    private string _safeCtaText = "Escanea para empezar";

    [ObservableProperty]
    private string _safeButtonText = "Revisar limpieza";

    [ObservableProperty]
    private string _safeCtaSubtitle = "Documentos o Descargas · Escanear (Ctrl+E) · luego Organizar (Ctrl+O)";

    [ObservableProperty]
    private string _safeToolTip = "Ctrl+Enter · primero escanea · liberar es opcional tras organizar";

    [ObservableProperty]
    private string _historyHint = "Historial vacío · solo en este PC";

    [ObservableProperty]
    private string _probeStatusText = "Sondeo: aún no · activa el check o «Sondear ahora» (sin tocar archivos)";

    [ObservableProperty]
    private string _appVersionText = $"v{typeof(MainViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "2.1.0-preview.22"}";

    [ObservableProperty]
    private string _windowTitleText = "StarvingDisk";

    /// <summary>Archivos listos para «Organizar carpeta» (todos los movibles, no solo seguros).</summary>
    [ObservableProperty]
    private int _organizeReadyCount;

    [ObservableProperty]
    private string _organizeHintText = string.Empty;

    [ObservableProperty]
    private string _organizeButtonText = "Organizar carpeta";

    [ObservableProperty]
    private string _organizeToolTip =
        "Ctrl+O · PDF, Word, Apps, Imágenes… · vista previa · no borra · Ctrl+Z · 100% local";

    /// <summary>Oculta el CTA Organizar cuando no hay nada que ordenar (p. ej. carpeta impecable).</summary>
    [ObservableProperty]
    private bool _organizeCtaVisible = true;

    /// <summary>En lista avanzada: CTA Organizar cuando no hay selección parcial.</summary>
    [ObservableProperty]
    private bool _listFooterOrganizeVisible;

    [ObservableProperty]
    private string _heroTrustText = "Vista previa · deshacer cuando sea posible";

    [ObservableProperty]
    private string _openFolderToolTip = "Abrir la carpeta actual en el Explorador";

    [ObservableProperty]
    private string _openFolderButtonText = "Abrir carpeta";

    [ObservableProperty]
    private string _summaryPanelTitle = "Tu carpeta en un vistazo";

    [ObservableProperty]
    private string _heroBadgeText = "LISTO PARA ACTUAR";

    [ObservableProperty]
    private string _heroBadgeAccentHex = "#3BA3FF";

    [ObservableProperty]
    private string _emptyListTitle = "Sin escaneo todavía";

    [ObservableProperty]
    private string _emptyListSubtitle = "Pulsa Escanear (Ctrl+E) para ver los archivos de la carpeta.";

    /// <summary>CTA «Ver resultado» / Abrir en lista vacía (carpeta impecable).</summary>
    [ObservableProperty]
    private bool _emptyListShowOpenFolder;

    /// <summary>CTA para quitar filtro/búsqueda cuando no hay filas visibles.</summary>
    [ObservableProperty]
    private bool _emptyListShowClearFilters;

    public string? LastReminderMessage { get; private set; }

    /// <summary>Pide un sondeo inmediato al host (MainWindow).</summary>
    public event Func<Task>? ProbeRequested;

    /// <summary>Pide enfocar la caja de búsqueda en la lista avanzada.</summary>
    public event Action? FocusSearchRequested;

    private Action<string, string>? _probeBalloon;

    public ActionViewModel ActionVM { get; }
    public ScanChangesViewModel ChangesVM { get; }

    public MainViewModel(
        SettingsStore settingsStore,
        ReminderService reminderService,
        SettingsViewModel settingsViewModel,
        ScanViewModel scanViewModel,
        ActionViewModel actionViewModel,
        ImpactPreviewService impactService,
        DocumentOrganizerService documentOrganizer,
        HistoryStore historyStore,
        FileActionService actionService,
        FilePreferenceStore? filePreferences = null,
        ProjectStore? projects = null,
        ProjectPlanService? projectPlans = null,
        IWindowsFolderResolver? windowsFolders = null)
    {
        _settingsStore = settingsStore;
        _windowsFolders = windowsFolders ?? new WindowsFolderResolver();
        ChangesVM = new(new ScanBaselineStore(Path.Combine(Path.GetDirectoryName(settingsStore.FilePath)!, "scan-baselines")));
        ChangesVM.NavigationRequested += NavigateFromChanges;
        ChangesVM.ReviewRequested += ReviewFromChanges;
        ChangesVM.ManageRequested += ManageBaselines;
        ChangesVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ScanChangesViewModel.Report) or nameof(ScanChangesViewModel.IsBusy))
            {
                OnPropertyChanged(nameof(ChangesViewHint));
                if (ReviewView == ReviewView.Changes) ApplyFilter();
            }
        };
        _filePreferences = filePreferences ?? new FilePreferenceStore();
        _projects = projects ?? new ProjectStore();
        _reminderService = reminderService;
        SettingsVM = settingsViewModel;
        ActionVM = actionViewModel;
        ActionVM.ChooseUnavailableTrash = ReviewUnavailableTrash;
        SettingsVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.RestartRequired))
            { ActionVM.RefreshUndoState(); NotifyActionCommands(); }
        };
        _impactService = impactService;
        _documentOrganizer = documentOrganizer;
        _historyStore = historyStore;
        _actionService = actionService;

        WeakReferenceMessenger.Default.Register<RequestFilesMessage>(this, (r, m) =>
        {
            m.Reply(((MainViewModel)r)._allItems);
        });

        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(this, (r, m) =>
        {
            var vm = (MainViewModel)r;
            vm.ScanVM.IsBusy = true;
            vm.ScanVM.IsProgressIndeterminate = false;
            vm.ScanVM.ProgressValue = 0;
            vm.ScanVM.BusyText = m.BusyText;
            vm.ScanVM.BusyTrustText = m.BusyTrustText;
        });

        WeakReferenceMessenger.Default.Register<ActionProgressMessage>(this, (r, m) =>
        {
            var vm = (MainViewModel)r;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!vm.ScanVM.IsBusy || !vm.ActionVM.IsExecuting) return;
                vm.ScanVM.ProgressValue = m.ProgressValue;
                vm.ScanVM.BusyText = vm.ActionVM.CancellationRequested ? vm.ActionVM.OperationState : m.BusyText;
            });

        });

        WeakReferenceMessenger.Default.Register<StarvingDisk.Messages.ActionCompletedMessage>(this, (r, m) =>
        {
            var vm = (MainViewModel)r;
            vm.ReceiveActionCompleted(m);
        });
        ScanVM = scanViewModel;
        ActionVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionViewModel.IsExecuting))
                SettingsVM.SetRecoveryWorkspaceBusy(ScanVM.IsBusy || ActionVM.IsExecuting);
            if (e.PropertyName == nameof(ActionViewModel.IsExecuting)) SelectWindowsFolderAndScanCommand.NotifyCanExecuteChanged();
            if (e.PropertyName == nameof(ActionViewModel.IsExecuting)) ChangesVM.NavigationEnabled = !ScanVM.IsBusy && !ActionVM.IsExecuting;
            if (e.PropertyName is nameof(ActionViewModel.IsExecuting) or nameof(ActionViewModel.CancellationRequested))
                CancelScanCommand.NotifyCanExecuteChanged();
            if (e.PropertyName is nameof(ActionViewModel.IsExecuting) or nameof(ActionViewModel.LastReport))
                OnPropertyChanged(nameof(ActivityButtonText));
        };
        WeakReferenceMessenger.Default.Register<InventoryRefreshRequestedMessage>(this, (r, _) =>
        {
            var vm = (MainViewModel)r;
            if (!vm.ScanVM.IsBusy && vm.ScanVM.ScanCommand.CanExecute(null)) vm.ScanVM.ScanCommand.Execute(null);
        });
        MapVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DiskMapViewModel.SelectedFile)) PreviewMapFileCommand.NotifyCanExecuteChanged();
        };
        ProjectsVM = new ProjectsViewModel(_projects, actionService, historyStore, projectPlans);
        ProjectsVM.MetadataChanged += RefreshProjectMetadata;
        ProjectsVM.CatalogChanged += RefreshProjectFilters;
        ProjectsVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectsViewModel.IsBusy))
            {
                ScanVM.IsBusy = ProjectsVM.IsBusy;
                ScanVM.CanPause = false;
                ScanVM.BusyText = ProjectsVM.IsBusy ? "Organizando proyecto…" : string.Empty;
            }
        };
        ProjectsVM.FilesMoved += files =>
        {
            ActionVM.RefreshUndoState();
            ReceiveActionCompleted(new StarvingDisk.Messages.ActionCompletedMessage(false,
                files.Count(f => !File.Exists(f.FullPath)), 0, files, ProjectsVM.Status, "", false, false));
        };
        ScanVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScanViewModel.FolderPath)) RefreshCurrentWindowsFolder();
            if (e.PropertyName == nameof(ScanViewModel.IsBusy))
            {
                ChangesVM.NavigationEnabled = !ScanVM.IsBusy && !ActionVM.IsExecuting;
                ActionVM.SetWorkspaceBusy(ScanVM.IsBusy);
                if (!ScanVM.IsBusy) CompleteScanPresentation();
                NotifyActionCommands();
            }
            if (e.PropertyName is nameof(ScanViewModel.LastResult) or nameof(ScanViewModel.IncludeSubfolders))
                OnPropertyChanged(nameof(PrimaryActionText));
        };

        _settings = _settingsStore.Load();
        RefreshCurrentWindowsFolder();
        RefreshProjectFilters();
        
        WeakReferenceMessenger.Default.RegisterAll(this);

        if (_settings.LastProbeUtc is DateTime probeAt)
        {
            ProbeStatusText =
                $"Sondeo: ~{ClassificationService.FormatBytes(_settings.LastProbeLiberableBytes)} para revisar · " +
                $"{_settings.LastProbeFileCount} arch. · {probeAt.ToLocalTime():dd/MM HH:mm}";
        }

        RefreshHistoryHint();
        ApplyFolderBranding(ScanVM.FolderPath, announceReady: true);
        RefreshEmptyListCopy();
    }



    private static bool PathsEqual(string a, string b)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
                return false;
            return string.Equals(
                Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [RelayCommand]
    private void UseDownloadsFolder() =>
        ScanVM.SelectFolder(GetDefaultDownloadsPath(),
            "Descargas lista · Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");

    [RelayCommand]
    private void UseDocumentsFolder() =>
        ScanVM.SelectFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Documentos listos · Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");

    [RelayCommand]
    private void UseDesktopFolder() =>
        ScanVM.SelectFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "Escritorio listo · Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");

    [RelayCommand]
    private void ShowOverview() => ActiveSection = "Overview";

    [RelayCommand]
    private void ShowAutoClean() => ActiveSection = "AutoClean";

    [RelayCommand]
    private Task ShowApplicationsAsync()
    {
        ActiveSection = "Applications";
        return ApplicationsVM.LoadIfNeededAsync();
    }

    [RelayCommand]
    private void ShowRules()
    {
        ActiveSection = "SmartRules";
        OpenRules();
    }

    [RelayCommand]
    private void ShowHistory()
    {
        ActiveSection = "History";
        OpenHistory();
    }

    [RelayCommand]
    private void ShowSettings() => ActiveSection = "Settings";

    [RelayCommand]
    private async Task SelectDownloadsAndScanAsync()
    {
        await SelectWindowsFolderAndScanAsync(WindowsFolder.Downloads);
    }

    [RelayCommand]
    private async Task SelectDocumentsAndScanAsync()
    {
        await SelectWindowsFolderAndScanAsync(WindowsFolder.Documents);
    }

    [RelayCommand]
    private async Task SelectDesktopAndScanAsync()
    {
        await SelectWindowsFolderAndScanAsync(WindowsFolder.Desktop);
    }

    [RelayCommand]
    private async Task OrganizeInOneClickAsync()
    {
        if (ScanVM.IsBusy) return;
        if (!HasScanResults || ScanVM.LastResult?.IncludesSubfolders != ScanVM.IncludeSubfolders)
            await ScanVM.ScanCommand.ExecuteAsync(null);
        if (ScanVM.LastResult?.IncludesSubfolders == true)
        {
            ActiveSection = "AutoClean";
            StatusText = "Marca los archivos que quieras organizar o enviar a la Papelera. Busca por nombre o ruta para acotar.";
            return;
        }
        if (ActionVM.OrganizeFolderCommand.CanExecute(null))
            ActionVM.OrganizeFolderCommand.Execute(null);
    }

    private void ApplyFolderBranding(string path, bool announceReady)
    {
        var name = ScanVM.FolderDisplayName;
        ScanVM.FolderDisplayName = name;
        // Con escaneo activo, títulos/CTAs los marca UpdateSafeCta (impecable / a organizar)
        if (!HasScanResults)
        {
            OpenFolderToolTip = string.IsNullOrEmpty(name)
                ? "Abrir la carpeta actual en el Explorador"
                : $"Abrir «{name}» en el Explorador de Windows";
            SummaryPanelTitle = string.IsNullOrEmpty(name)
                ? "Tu carpeta en un vistazo"
                : $"«{name}» en un vistazo";
            WindowTitleText = string.IsNullOrEmpty(name) ? "StarvingDisk" : $"StarvingDisk — {name}";
        }

        if (announceReady && !HasScanResults)
        {
            SummaryText = "Listo · escanea y organiza";
            StatusText =
                $"«{name}» lista · Escanear (Ctrl+E) → Organizar (Ctrl+O) · vista previa · no borra · 100% local.";
        }
    }

    public AppSettings SettingsSnapshot()
    {
        _settings.Theme = SettingsVM.Theme;
        _settings.AnimationsEnabled = SettingsVM.AnimationsEnabled;
        _settings.WatchFolder = ScanVM.FolderPath;
        _settings.BackgroundProbeEnabled = SettingsVM.BackgroundProbeEnabled;
        _settings.ProtectRecentDays = SettingsVM.ProtectRecentDays;
        return _settings;
    }

    public void Receive(StatusMessage message) => StatusText = message.Text;
    public void Receive(ProbeRequestedMessage message) => _ = ProbeRequested?.Invoke();

    public void AttachProbeBalloon(Action<string, string> showBalloon) => _probeBalloon = showBalloon;

    public void OnBackgroundProbeResult(ProbeResult result)
    {
        try
        {
            _settings = _settingsStore.Update(settings =>
            {
                settings.LastProbeLiberableBytes = result.LiberableBytesEstimate;
                settings.LastProbeFileCount = result.FileCount;
                settings.LastProbeUtc = result.TimestampUtc;
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { StatusText = "El sondeo terminó, pero no se guardó su estado. Los ajustes existentes se conservan."; }

        var liberable = ClassificationService.FormatBytes(result.LiberableBytesEstimate);
        ProbeStatusText =
            result.LiberableBytesEstimate > 0
                ? $"Último sondeo · ~{liberable} para revisar · {result.FileCount} archivos · {result.TimestampUtc.ToLocalTime():dd/MM HH:mm}"
                : $"Último sondeo · {result.FileCount} archivos · carpeta en buen estado · {result.TimestampUtc.ToLocalTime():dd/MM HH:mm}";

        _trayTooltip?.Invoke(
            result.LiberableBytesEstimate > 0
                ? $"StarvingDisk · ~{liberable} para revisar"
                : "StarvingDisk · al día · Organizar");

        // Aviso solo si hay bastante basura estimada
        if (result.LiberableBytesEstimate >= 200L * 1024 * 1024 || result.LikelyJunkCount >= 25)
        {
            _probeBalloon?.Invoke(
                "StarvingDisk",
                $"~{liberable} en {result.LikelyJunkCount} candidatos para revisar. Abre la app para decidir qué conservar.");
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedReviewFilterChanged(ReviewFilterOption value) => ApplyFilter();
    partial void OnSelectedCategoryChanged(FileCategory value) => ApplyFilter();

    private bool CanReviewFile(FileItemViewModel? file) => file is not null && !ScanVM.IsBusy;

    [RelayCommand(CanExecute = nameof(CanReviewFile))]
    private void KeepFile(FileItemViewModel? file) => SaveFileDecision(file, FileDecision.Keep);

    [RelayCommand(CanExecute = nameof(CanReviewFile))]
    private void ProtectFile(FileItemViewModel? file) => SaveFileDecision(file, FileDecision.Protect);

    [RelayCommand(CanExecute = nameof(CanReviewFile))]
    private void ReviewLater(FileItemViewModel? file) => SaveFileDecision(file, FileDecision.ReviewLater);

    [RelayCommand(CanExecute = nameof(CanReviewFile))]
    private void ResetFileDecision(FileItemViewModel? file) => SaveFileDecision(file, FileDecision.None);

    private void SaveFileDecision(FileItemViewModel? item, FileDecision decision)
    {
        if (!CanReviewFile(item) || item is null) return;
        try
        {
            var settings = _settingsStore.LoadForAction();
            _filePreferences.Set(item.FullPath, decision);
            var file = item.Model;
            if (file.ProtectionReason == FileDecisionService.UserProtectionReason)
            {
                file.IsProtected = false;
                file.ProtectionReason = null;
            }
            file.UserDecision = FileDecision.None;
            file.SuggestedAction = SuggestedAction.Review;
            file.IsSafeSuggestion = false;
            file.CustomDestination = null;
            file.MatchedRuleName = null;
            file.DuplicateGroupId = null;
            file.IsDuplicateKeeper = false;
            new ProtectionService().Apply([file], settings);
            new ClassificationService().Classify([file], settings.Rules);
            FileDecisionService.Apply([file], _filePreferences.Load());
            ProjectStore.Apply([file], _projects.Load());
            item.Refresh();
            RebuildCategories();
            ApplyFilter();
            RebuildSummaryCards();
            UpdateSafeCta();
            NotifyActionCommands();
            StatusText = decision switch
            {
                FileDecision.Keep => $"Conservar «{item.Name}»: no irá a la papelera; puedes organizarlo. Decisión guardada para esta ruta.",
                FileDecision.Protect => $"«{item.Name}» protegido: no se moverá ni eliminará. Decisión guardada para esta ruta.",
                FileDecision.ReviewLater => $"«{item.Name}» queda para revisar después. No se moverá ni eliminará hasta restablecer la decisión.",
                _ => $"Decisión restablecida para «{item.Name}». Las protecciones del sistema siguen activas; reescanea para actualizar duplicados."
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            StatusText = $"No se pudo actualizar la decisión: {ex.Message}";
        }
    }

    public void PersistSettings()
    {
        try { _settings = _settingsStore.Update(settings => settings.WatchFolder = ScanVM.FolderPath); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { StatusText = "No se guardó la última carpeta. Los ajustes existentes se conservan."; }
    }

    [RelayCommand]
    private void RunProbeNow()
    {
        StatusText =
            "Sondeo ligero · sin tocar archivos · 100% local · resultado en bandeja y aquí.";
        _ = ProbeRequested?.Invoke();
    }



    private void RebuildItemsFromModels(List<FileItem> models)
    {
        _allItems = models
            .OrderByDescending(f => f.IsSafeSuggestion)
            .ThenByDescending(f => f.SizeBytes)
            .Select(f => new FileItemViewModel(f))
            .ToList();

        foreach (var item in _allItems)
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileItemViewModel.IsSelected) && !_batchingSelection)
                    UpdateSelectionStats();
            };

        RebuildCategories();
        ApplyFilter();
        RebuildSummaryCards();
        UpdateSafeCta();
        NotifyActionCommands();
    }

    [RelayCommand(CanExecute = nameof(CanCreateFolderAndMove))]
    private void CreateFolderAndMove()
    {
        var selected = _allItems.Where(f => f.IsSelected && f.CanSelect).ToList();
        var parent = _documentOrganizer.GetOrganizationRoot(ScanVM.FolderPath);

        var dialog = new InputDialog(
            "Crear carpeta",
            selected.Count > 0
                ? $"Nombre de la subcarpeta (dentro de:\n{parent})\n\n" +
                  $"Se organizarán {selected.Count} archivo(s) con vista previa · nada a la papelera · 100% local."
                : $"Nombre de la subcarpeta nueva (dentro de:\n{parent})\n\n" +
                  "Solo crea la carpeta · puedes mover archivos después con vista previa · 100% local.",
            "Nueva carpeta")
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ResultText))
            return;

        string folderPath;
        try
        {
            folderPath = selected.Count == 0
                ? _documentOrganizer.CreateCustomFolder(parent, dialog.ResultText)
                : _documentOrganizer.ResolveCustomFolder(parent, dialog.ResultText);
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo crear la carpeta: {ex.Message}";
            return;
        }

        var folderName = Path.GetFileName(
            folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (selected.Count == 0)
        {
            StatusText =
                $"Subcarpeta «{folderName}» creada · abierta en el Explorador · 100% local.";
            try
            {
                Process.Start(new ProcessStartInfo { FileName = folderPath, UseShellExecute = true });
            }
            catch { /* ignore */ }
            return;
        }

        ReviewMoveToFolder(selected, folderPath);
    }

    private bool CanMoveToExistingFolder() => CanCreateFolderAndMove() && HasSelection;

    [RelayCommand(CanExecute = nameof(CanMoveToExistingFolder))]
    private void MoveToExistingFolder()
    {
        if (!CanMoveToExistingFolder()) return;
        var selected = _allItems.Where(file => file.IsSelected && file.CanSelect).ToList();
        if (selected.Count == 0) return;
        ChooseDestination(selected, "Elegir destino para los archivos marcados");
    }

    private bool CanMoveFileToExistingFolder(FileItemViewModel? file) =>
        CanCreateFolderAndMove() && file is not null && (file.CanSelect || file.Model.CanReviewDespiteRecency);

    [RelayCommand(CanExecute = nameof(CanMoveFileToExistingFolder))]
    private void MoveFileToExistingFolder(FileItemViewModel? file)
    {
        if (!CanMoveFileToExistingFolder(file) || !_allItems.Contains(file!)) return;
        ChooseDestination([file!], "Elegir destino para el archivo");
    }

    private void ChooseDestination(List<FileItemViewModel> files, string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (dialog.ShowDialog(Application.Current.MainWindow) == true)
            ReviewMoveToFolder(files, dialog.FolderName);
    }

    private UnavailableRecycleChoice ReviewUnavailableTrash(IReadOnlyList<FileItemViewModel> files)
    {
        var dialog = new UnavailableRecycleWindow(files) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return UnavailableRecycleChoice.Cancel;
        if (dialog.Choice == UnavailableRecycleChoice.Move && files.All(CanMoveFileToExistingFolder))
            ChooseDestination(files.ToList(), "Elegir carpeta de recuperación");
        return dialog.Choice;
    }

    private void ReviewMoveToFolder(List<FileItemViewModel> selected, string folderPath)
    {
        try { folderPath = LocalVolumeAliases.Resolve(folderPath); }
        catch (IOException)
        {
            StatusText = "No se pudo resolver la unidad de destino.";
            return;
        }
        if (new ProtectionService().GetPathProtectionReason(folderPath) is { } blocked)
        {
            StatusText = $"No se puede usar ese destino: {blocked}.";
            return;
        }
        var destinations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var distinctDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in selected)
        {
            var target = Path.Combine(folderPath, Path.GetFileName(row.FullPath));
            if (File.Exists(target) || Directory.Exists(target) || !distinctDestinations.Add(target))
            {
                StatusText = $"El destino «{target}» ya está ocupado o se repite en la selección. Elige otro destino o cambia la selección.";
                return;
            }
            destinations.Add(row.FullPath, target);
        }
        var requests = selected.Select(view =>
        {
            var file = JsonSerializer.SerializeToElement(view.Model).Deserialize<FileItem>()!;
            file.SuggestedAction = SuggestedAction.MoveToCustom;
            file.CustomDestination = folderPath;
            return (View: view, File: file);
        }).ToArray();
        var leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));
        var folderName = leaf.Length > 0 ? leaf : folderPath;
        var preview = _impactService.Build(requests.Select(request => request.File), safeOnly: false,
            destinationResolver: file => destinations[file.FullPath], includeReviewedRecent: true);
        var n = selected.Count;
        var previewWin = new PreviewWindow(
            preview,
            n == 1
                ? $"Organizar 1 archivo → «{folderName}»"
                : $"Organizar {n} archivos → «{folderName}»",
            $"Destino: {folderPath}\n\nRevisa los orígenes y confirma para mover. Ctrl+Z deshace.",
            dryRun: false, exactDestinations: true)
        {
            Owner = Application.Current.MainWindow
        };

        if (previewWin.ShowDialog() != true || !previewWin.Confirmed)
        {
            StatusText = "Movimiento cancelado. Se conservó la selección.";
            return;
        }

        _ = ActionVM.RunReviewedMoveAsync(selected, folderPath, requests, destinations);
    }

    private bool CanCreateFolderAndMove() => !ScanVM.IsBusy && !ActionVM.IsExecuting && HasScanResults;

    [RelayCommand]
    private void OpenOrganizedFolder()
    {
        try
        {
            var root = _documentOrganizer.GetOrganizationRoot(ScanVM.FolderPath);
            Directory.CreateDirectory(root);
            Process.Start(new ProcessStartInfo
            {
                FileName = root,
                UseShellExecute = true
            });

            var name = ScanVM.FolderDisplayName;
            StatusText = HasScanResults && OrganizeReadyCount == 0 && _allItems.Count == 0
                ? $"Resultado abierto · «{name}» · PDF, Word, Apps… · 100% local"
                : $"«{name}» en el Explorador · si hay sueltos, Organizar (Ctrl+O).";
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo abrir la carpeta: {ex.Message}";
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void BrowseFolder()
    {
        if (!CanEditSelection()) return;
        var dialog = new OpenFolderDialog
        {
            Title = "Elegir carpeta a organizar — StarvingDisk",
            Multiselect = false
        };

        if (Directory.Exists(ScanVM.FolderPath))
            dialog.InitialDirectory = ScanVM.FolderPath;

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            ScanVM.SelectFolder(
                dialog.FolderName,
                $"Carpeta «{ScanVM.FolderDisplayName}» lista. " +
                "Escanear (Ctrl+E / Enter) → Organizar (Ctrl+O) · vista previa.");
        }
    }

    [RelayCommand]
    private void OpenRules()
    {
        _settings = _settingsStore.Load();
        var rulesVm = new RulesViewModel(_settingsStore, _settings);
        var window = new RulesWindow(rulesVm)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
        _settings = _settingsStore.Load();
        var n = _settings.Rules.Count(r => r.IsEnabled);
        StatusText = n == 0
            ? "Sin reglas extra activas · Organizar carpeta (Ctrl+O) sigue funcionando."
            : $"{n} reglas activas · vuelve a escanear (Ctrl+E) para aplicarlas.";
    }

    //[RelayCommand]
    private void OpenHistory()
    {
        var window = new HistoryWindow(_historyStore, _actionService, ActionVM)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
        RefreshHistoryHint();
        ActionVM.RefreshUndoState();
        StatusText = "Historial y recibos locales · las restauraciones requieren revisión y confirmación · Ctrl+H.";
    }

    [RelayCommand]
    private void ShowAdvanced()
    {
        SettingsVM.ShowSummaryView = false;
        StatusText = HasScanResults
            ? $"Lista avanzada · «{ScanVM.FolderDisplayName}» · revisa destinos · Ctrl+O organiza todo"
            : "Escanea (Ctrl+E) para usar la lista y luego Organizar (Ctrl+O).";
    }

    [RelayCommand]
    private void ShowSummary()
    {
        SettingsVM.ShowSummaryView = true;
        RebuildSummaryCards();
        if (HasScanResults)
            StatusText =
                OrganizeReadyCount > 0
                    ? $"Resumen · «{ScanVM.FolderDisplayName}» · Organizar (Ctrl+O) o Liberar con vista previa."
                    : $"Resumen · «{ScanVM.FolderDisplayName}» · Ver resultado o elige otra carpeta.";
    }

    [RelayCommand]
    private void FocusSearch()
    {
        ActiveSection = "AutoClean";
        SettingsVM.ShowSummaryView = false;
        StatusText = HasScanResults
            ? $"Buscar en «{ScanVM.FolderDisplayName}» · filtra antes de Organizar o liberar."
            : "Escanea primero (Ctrl+E); luego Ctrl+F filtra la lista.";
        FocusSearchRequested?.Invoke();
    }

    public bool CanCancelCurrentOperation => !ActionVM.IsExecuting || ActionVM.CanCancelOperation;

    [RelayCommand(CanExecute = nameof(CanCancelCurrentOperation))]
    private void CancelScan()
    {
        if (!CanCancelCurrentOperation) return;
        ProjectsVM.CancelCommand.Execute(null);
        if (ScanVM.StopScanCommand.CanExecute(null))
            ScanVM.StopScanCommand.Execute(null);
        ActionVM.CancelActions();
        ScanVM.BusyText = ActionVM.IsExecuting ? ActionVM.OperationState : "Cancelando… · lo ya aplicado se deshace con Ctrl+Z";
        ScanVM.BusyTrustText = "Cancelación segura · 100% local · sin nube";
    }

    [RelayCommand]
    private void SelectCategory(CategoryCountViewModel? category)
    {
        if (category is null) return;
        SelectedCategory = category.Category;
        foreach (var c in Categories)
            c.IsSelected = c.Category == category.Category;
        SettingsVM.ShowSummaryView = false;
    }

    private bool CanEditSelection() => !ScanVM.IsBusy;

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void SelectAllVisible()
    {
        SetRowSelection(Files.Where(f => f.CanSelect), _ => true);
        UpdateSelectionStats();
        StatusText = SelectedCount == 0
            ? "Nada aplicable visible · quita filtros o Organizar (Ctrl+O) si hay sueltos."
            : SelectedCount == 1
                ? "1 archivo seleccionado · Aplicar con vista previa · o Organizar todo (Ctrl+O)."
                : $"{SelectedCount} seleccionados · {SelectedSizeText} · Aplicar o Organizar (Ctrl+O).";
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void SelectNone()
    {
        SetRowSelection(_allItems, _ => false);
        UpdateSelectionStats();
        StatusText = OrganizeReadyCount > 0
            ? "Selección vacía · Organizar todo con Ctrl+O o marca archivos."
            : "Selección vacía.";
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void SelectSafeVisible()
    {
        SetRowSelection(Files, f => f.IsSafeSuggestion && f.CanApply);
        UpdateSelectionStats();
        StatusText = SelectedCount == 0
            ? "No hay seguras visibles · prueba Organizar (Ctrl+O) o quita el filtro."
            : SelectedCount == 1
                ? "1 segura seleccionada · Aplicar con vista previa · 100% local."
                : $"{SelectedCount} seguras seleccionadas · Aplicar con vista previa · 100% local.";
    }
    [RelayCommand]
    private void OpenFile(FileItemViewModel? item)
    {
        if (item is null || !File.Exists(item.FullPath))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo abrir: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ShowInExplorer(FileItemViewModel? item)
    {
        if (item is null || !File.Exists(item.FullPath))
            return;

        try
        {
            Process.Start("explorer.exe", $"/select,\"{item.FullPath}\"");
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo abrir el explorador: {ex.Message}";
        }
    }

    public async Task CheckWeeklyReminderAsync(Action<string, string> showBalloon)
    {
        try
        {
            if (!_reminderService.ShouldRemind(_settings))
                return;

            var probe = await _reminderService.ProbeFolderAsync(ScanVM.FolderPath);
            if (probe is null)
                return;

            var (count, bytes) = probe.Value;
            if (count < 20 && bytes < 200L * 1024 * 1024)
            {
                _reminderService.MarkReminded(_settings);
                return;
            }

            var size = ClassificationService.FormatBytes(bytes);
            LastReminderMessage = $"{count} archivos · {size}";
            showBalloon(
                "StarvingDisk",
                $"Hay {count} archivos sueltos ({size}). Abre la app → Escanear y Organizar carpeta (Ctrl+O).");
            _reminderService.MarkReminded(_settings);
            _trayTooltip?.Invoke($"StarvingDisk · {count} por organizar");
        }
        catch
        {
            // silencioso
        }
    }

    public void AttachTrayTooltip(Action<string> setTooltip)
    {
        _trayTooltip = setTooltip;
        var name = ScanVM.FolderDisplayName;
        setTooltip(string.IsNullOrEmpty(name)
            ? "StarvingDisk · clic der. Organizar · 100% local"
            : $"StarvingDisk · {name} · Organizar · 100% local");
    }

    private void RebuildSummaryCards()
    {
        SummaryCards.Clear();
        if (_allItems.Count == 0)
        {
            if (HasScanResults)
            {
                SummaryCards.Add(new SummaryCardViewModel(
                    "Inventario actual",
                    "0 archivos",
                    "Consulta el alcance y las omisiones del análisis",
                    "#8FB0D4"));
                SummaryCards.Add(new SummaryCardViewModel(
                    "Espacio liberado",
                    "Sin atribución",
                    "Un inventario vacío no acredita espacio recuperado",
                    "#3BA3FF"));
                SummaryCards.Add(new SummaryCardViewModel(
                    "Siguiente paso",
                    "Revisar",
                    "Abre la carpeta o realiza un nuevo análisis",
                    "#8FB0D4"));
                SummaryCards.Add(new SummaryCardViewModel(
                    "Procesamiento",
                    "Local",
                    "Sin cuenta · sin nube",
                    "#047857"));
            }
            return;
        }

        var models = _allItems.Select(i => i.Model).ToList();
        var safe = _impactService.Build(models, safeOnly: true);
        var all = _impactService.Build(models, safeOnly: false);

        var junk = models.Count(m => m.Category == FileCategory.Junk && m.IsSafeSuggestion);
        var dups = models.Count(m => m.Category == FileCategory.Duplicates && m.IsSafeSuggestion);
        var installers = models.Count(m => m.Category == FileCategory.Installers && m.IsSafeSuggestion);
        var docs = models.Count(m => m.Category == FileCategory.Documents);

        // Organizar primero: promesa principal del producto
        var organizeCount = models.Count(m =>
            !m.IsProtected && !m.IsInventoryOnly && m.SuggestedAction is not
                (SuggestedAction.Review or SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate));
        SummaryCards.Add(new SummaryCardViewModel(
            "Para organizar",
            organizeCount.ToString(),
            organizeCount == 0
                ? "Sin propuestas de organización · revisa los archivos"
                : organizeCount == 1
                    ? "1 archivo · Ctrl+O · vista previa"
                    : $"{organizeCount} archivos · PDF, Word, Apps… · Ctrl+O",
            "#3BA3FF"));

        SummaryCards.Add(new SummaryCardViewModel(
            "Propuesto para papelera",
            ClassificationService.FormatBytes(safe.BytesLiberable),
            safe.TrashCount == 0
                ? (organizeCount > 0
                    ? "Nada a papelera · prioriza Organizar"
                    : "Nada a papelera por ahora")
                : $"{safe.TrashCount} a papelera · requiere revisión",
            "#34D399"));

        SummaryCards.Add(new SummaryCardViewModel(
            "Temporales y duplicados sugeridos",
            $"{junk + dups}",
            junk + dups == 0
                ? (organizeCount > 0
                    ? "Nada urgente · prioriza Organizar"
                    : "Sin candidatos sugeridos en estas categorías")
                : $"{junk} temporales · {dups} duplicados",
            junk + dups == 0 ? "#8FB0D4" : "#F87171"));

        SummaryCards.Add(new SummaryCardViewModel(
            "Documentos e instaladores",
            $"{docs + installers}",
            docs + installers == 0
                ? "Ninguno suelto en el primer nivel"
                : $"{docs} documentos · {installers} apps/instaladores",
            "#F59E0B"));

        SummaryCards.Add(new SummaryCardViewModel(
            "Protegidos",
            safe.ProtectedCount.ToString(),
            safe.ProtectedCount == 0
                ? "Sin archivos marcados como protegidos"
                : $"No se tocan · recientes / blanca · revisar: {all.ReviewCount}",
            "#8FB0D4"));
    }

    private void UpdateSafeCta()
    {
        var models = _allItems.Select(i => i.Model).ToList();
        var safe = _impactService.Build(models, safeOnly: true);
        var allMovable = models.Count(m =>
            !m.IsProtected && !m.IsInventoryOnly && m.SuggestedAction is not
                (SuggestedAction.Review or SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate));
        OrganizeReadyCount = allMovable;

        var inventoryEmpty = HasScanResults && _allItems.Count == 0;
        OrganizeCtaVisible = !HasScanResults || allMovable > 0;

        OrganizeHintText = !HasScanResults
            ? string.Empty
            : inventoryEmpty
                ? "Sin archivos en el inventario actual · abre la carpeta o vuelve a analizar."
                : allMovable == 0
                    ? "Nada que organizar · revisa protegidos o elige otra carpeta."
                    : allMovable == 1
                        ? "1 archivo listo · Ctrl+O con vista previa · nada se borra."
                        : $"{allMovable} listos · un clic crea PDF, Word, Apps… · vista previa.";

        OrganizeButtonText = !HasScanResults || allMovable == 0
            ? "Organizar carpeta"
            : allMovable == 1
                ? "Organizar · 1 archivo"
                : $"Organizar · {allMovable}";

        OrganizeToolTip = !HasScanResults
            ? "Ctrl+O · primero escanea una carpeta (Ctrl+E) · 100% local"
            : allMovable == 0
                ? "No hay sueltos pendientes · usa «Ver resultado» o otra carpeta · 100% local"
                : allMovable == 1
                    ? "Ctrl+O · 1 archivo · vista previa · no borra · Ctrl+Z · 100% local"
                    : $"Ctrl+O · {allMovable} archivos · PDF, Word, Apps… · vista previa · no borra · 100% local";

        var actions = safe.TrashCount + safe.MoveCount;
        SafeButtonText = actions == 0 || safe.BytesLiberable == 0
            ? "Revisar limpieza"
            : $"Revisar · {ClassificationService.FormatBytes(safe.BytesLiberable)} para papelera";

        if (!HasScanResults)
        {
            SafeCtaText = "Escanea para empezar";
            SafeCtaSubtitle = "Documentos o Descargas · Escanear (Ctrl+E) · luego Organizar (Ctrl+O)";
            HeroBadgeText = "ORGANIZA EN UN CLIC";
            HeroBadgeAccentHex = "#3BA3FF";
            SafeToolTip = "Ctrl+Enter · primero escanea una carpeta";
        }
        else if (allMovable > 0 && actions == 0)
        {
            // Caso principal de producto: hay qué organizar, nada urgente a papelera
            SafeCtaText = allMovable == 1
                ? "1 archivo por organizar"
                : $"{allMovable} archivos por organizar";
            SafeCtaSubtitle =
                "Ctrl+O · PDF, Word, Apps… · vista previa · nada se borra · 100% local.";
            HeroBadgeText = "LISTO PARA ORGANIZAR";
            HeroBadgeAccentHex = "#3BA3FF";
            SafeToolTip = "Nada a papelera ahora · usa Organizar carpeta (Ctrl+O) · 100% local";
        }
        else if (allMovable > 0)
        {
            // Organizar + liberar: prioriza organizar en el mensaje principal
            SafeCtaText =
                $"Organiza {allMovable} · {ClassificationService.FormatBytes(safe.BytesLiberable)} propuestos para papelera";
            SafeCtaSubtitle =
                "Organizar (Ctrl+O) · revisar propuestas para papelera · vista previa · 100% local";
            HeroBadgeText = "ORGANIZAR Y REVISAR";
            HeroBadgeAccentHex = "#3BA3FF";
            SafeToolTip =
                $"Ctrl+Enter · revisar {ClassificationService.FormatBytes(safe.BytesLiberable)} para papelera · no es espacio liberado";
        }
        else if (actions == 0)
        {
            SafeCtaText = inventoryEmpty ? "Sin archivos en el inventario actual" : "Archivos pendientes de revisión";
            SafeCtaSubtitle = inventoryEmpty
                ? "Puedes abrir la carpeta o volver a analizar; consulta la cobertura y las omisiones."
                : "No hay propuestas aplicables. Abre Archivos para revisar su estado y sus protecciones.";
            HeroBadgeText = inventoryEmpty ? "INVENTARIO SIN ARCHIVOS" : "REVISIÓN MANUAL";
            HeroBadgeAccentHex = "#FBBF24";
            SafeToolTip = inventoryEmpty ? "Revisa la carpeta y el alcance del análisis" : "Revisa los archivos y sus protecciones antes de elegir cambios";
        }
        else
        {
            SafeCtaText = $"Revisar limpieza · {ClassificationService.FormatBytes(safe.BytesLiberable)} para papelera";
            SafeCtaSubtitle =
                $"{safe.TrashCount} a papelera · vista previa · Ctrl+Z · 100% local";
            HeroBadgeText = safe.BytesLiberable > 0 ? "PAPELERA POR REVISAR" : "LISTO PARA ACTUAR";
            HeroBadgeAccentHex = safe.BytesLiberable > 0 ? "#FBBF24" : "#34D399";
            SafeToolTip =
                $"Ctrl+Enter · {safe.TrashCount} a papelera · {ClassificationService.FormatBytes(safe.BytesLiberable)} · no organiza";
        }

        // CTA de abrir: tras dejar la carpeta impecable, invita a ver el resultado
        var showResult = HasScanResults && allMovable == 0 && _allItems.Count == 0;
        OpenFolderButtonText = showResult ? "Ver resultado" : "Abrir carpeta";
        OpenFolderToolTip = showResult
            ? (string.IsNullOrEmpty(ScanVM.FolderDisplayName)
                ? "Abrir la carpeta para revisar el resultado"
                : $"Abrir «{ScanVM.FolderDisplayName}» para revisar el resultado")
            : (string.IsNullOrEmpty(ScanVM.FolderDisplayName)
                ? "Abrir la carpeta actual en el Explorador"
                : $"Abrir «{ScanVM.FolderDisplayName}» · si hay sueltos, Organizar (Ctrl+O)");

        if (showResult && !string.IsNullOrEmpty(ScanVM.FolderDisplayName))
        {
            SummaryPanelTitle = $"«{ScanVM.FolderDisplayName}» · inventario sin archivos";
            if (!ScanVM.IsBusy)
                WindowTitleText = $"StarvingDisk — {ScanVM.FolderDisplayName} · inventario sin archivos";
        }
        else if (HasScanResults && allMovable > 0 && !string.IsNullOrEmpty(ScanVM.FolderDisplayName))
        {
            SummaryPanelTitle = $"«{ScanVM.FolderDisplayName}» · listo para organizar";
            if (!ScanVM.IsBusy)
                WindowTitleText = $"StarvingDisk — {ScanVM.FolderDisplayName} · {allMovable} a organizar";
        }
        else if (!string.IsNullOrEmpty(ScanVM.FolderDisplayName))
        {
            SummaryPanelTitle = $"«{ScanVM.FolderDisplayName}» en un vistazo";
            if (!ScanVM.IsBusy)
                WindowTitleText = $"StarvingDisk — {ScanVM.FolderDisplayName}";
        }
        else
        {
            SummaryPanelTitle = "Tu carpeta en un vistazo";
            if (!ScanVM.IsBusy)
                WindowTitleText = "StarvingDisk";
        }

        HeroTrustText = showResult
            ? "El inventario actual no acredita espacio liberado · consulta Actividad"
            : OrganizeReadyCount > 0
                ? "Organizar no borra · vista previa · Ctrl+Z · 100% local"
                : "Vista previa · papelera Windows · Ctrl+Z · 100% local";

        if (HasScanResults && !ScanVM.IsBusy && ScanVM.LastResult is { } coverage && (coverage.IsPartial || coverage.IncludesSubfolders))
            WindowTitleText = $"StarvingDisk — {ScanVM.FolderDisplayName} · {(coverage.IncludesSubfolders ? "inventario" : "cobertura parcial")}";

        RefreshListFooterOrganizeVisible();
        NotifyActionCommands();
    }

    private void RefreshListFooterOrganizeVisible() =>
        ListFooterOrganizeVisible = OrganizeCtaVisible && !HasSelection && HasScanResults && OrganizeReadyCount > 0;

    private void RefreshEmptyListCopy()
    {
        EmptyListShowOpenFolder = false;
        EmptyListShowClearFilters = false;

        if (!HasScanResults)
        {
            EmptyListTitle = "Sin escaneo todavía";
            EmptyListSubtitle =
                "Escanear (Ctrl+E o Enter) · luego Organizar (Ctrl+O) crea PDF, Word, Apps… con vista previa.";
        }
        else if (ReviewView == ReviewView.Changes)
        {
            EmptyListTitle = ChangesVM.IsBusy ? "Preparando novedades…" : !ChangesVM.Report.Compared ? "Aún no hay una comparación disponible"
                : ChangesVM.Report.Added + ChangesVM.Report.Modified == 0 ? "Sin archivos nuevos o modificados" : "Sin novedades con estos filtros";
            EmptyListSubtitle = ChangesVM.IsBusy ? "La lista se actualizará al terminar la comparación." : !ChangesVM.Report.Compared
                ? "Analiza la misma carpeta con el mismo alcance para comparar. Consulta el estado de la referencia en Resumen."
                : ChangesVM.Report.Added + ChangesVM.Report.Modified == 0 ? "No hay novedades presentes en esta comparación. Las rutas que ya no aparecen se consultan en Resumen."
                : "Prueba otra búsqueda, prioridad o proyecto, o restablece los filtros para ver todos los archivos.";
            EmptyListShowClearFilters = !ChangesVM.IsBusy;
        }
        else if (_allItems.Count == 0)
        {
            EmptyListTitle = "Sin archivos en el inventario actual";
            EmptyListSubtitle = ScanVM.LastResult?.IsPartial == true
                ? "Hay rutas omitidas o límites alcanzados. Consulta la cobertura en el resumen."
                : "Puedes abrir la carpeta o volver a analizar para comprobar su contenido actual.";
            EmptyListShowOpenFolder = true;
        }
        else if (ReviewView == ReviewView.Large)
        {
            EmptyListTitle = "Sin coincidencias de 100 MB o más";
            EmptyListSubtitle = "El tamaño es una ayuda para revisar; no indica que un archivo sea basura.";
            EmptyListShowClearFilters = true;
        }
        else if (ReviewView == ReviewView.Pending)
        {
            EmptyListTitle = "Sin pendientes con estos filtros";
            EmptyListSubtitle = "Aquí aparecen los archivos marcados para revisar después.";
            EmptyListShowClearFilters = true;
        }
        else if (SelectedReviewFilter.Decision is not null || !string.IsNullOrWhiteSpace(SearchText) || SelectedCategory != FileCategory.All || SelectedReviewFilter.Priority is not null ||
                 SelectedProjectFilter?.ProjectId is not null || SelectedProjectFilter?.OnlyUnassigned == true || DateFilter != FileDateFilter.All)
        {
            EmptyListTitle = "Nada con este filtro";
            EmptyListSubtitle = "Quita el filtro para ver sueltos y Organizar (Ctrl+O).";
            EmptyListShowClearFilters = true;
        }
        else
        {
            EmptyListTitle = "Nada que mostrar aquí";
            EmptyListSubtitle = "Cambia el filtro o limpia la búsqueda · luego Organizar (Ctrl+O).";
            EmptyListShowClearFilters = true;
        }
    }

    [RelayCommand]
    private void ClearListFilters()
    {
        ReviewView = ReviewView.All;
        SearchText = string.Empty;
        SelectedReviewFilter = ReviewFilterChoices[0];
        SelectedProjectFilter = AllProjectsFilter;
        DateFilter = FileDateFilter.All;
        SelectedCategory = FileCategory.All;
        foreach (var c in Categories)
            c.IsSelected = c.Category == FileCategory.All;
        StatusText = HasScanResults
            ? $"Filtros quitados · {Files.Count} visibles · Organizar con Ctrl+O si hay sueltos."
            : "Filtros quitados.";
    }

    private void RefreshHistoryHint()
    {
        var last = _historyStore.Load().FirstOrDefault(s => !s.WasDryRun);
        if (_historyStore.ReadError is { } error) { HistoryHint = error; return; }
        if (last is null)
        {
            HistoryHint = "Historial vacío · Ctrl+H · organiza y verás el registro aquí";
            return;
        }

        var when = last.TimestampUtc.ToLocalTime().ToString("dd/MM HH:mm");
        if (last.DeletedPermanentlyCount > 0)
            HistoryHint = $"Ctrl+H · {when} · {last.DeletedPermanentlyCount} de eliminación permanente";
        else if (last.BytesTrashed > 0)
            HistoryHint = $"Ctrl+H · {when} · {ClassificationService.FormatBytes(last.BytesTrashed)} enviados a papelera";
        else if (last.MovedCount > 0)
            HistoryHint =
                last.MovedCount == 1
                    ? $"Ctrl+H · {when} · 1 organizado"
                    : $"Ctrl+H · {when} · {last.MovedCount} organizados";
        else
            HistoryHint = $"Ctrl+H · última actividad {when}";
    }



    private void ApplyFilter()
    {
        if (_updatingReviewFilters) return;
        Files.Clear();
        var search = FileSearchQuery.Parse(SearchText);
        var now = DateTime.UtcNow;
        IEnumerable<FileItemViewModel> query = _allItems.Where(f => FileListOrdering.MatchesView(f.Model, ReviewView,
            ReviewView == ReviewView.Changes && ChangesVM.HasCurrentChange(f.Model)));

        query = query.Where(f => FileListOrdering.MatchesDate(f.Model, DateFilter, now) &&
            FileReviewFilter.Matches(f.Model, SelectedCategory, SelectedReviewFilter.Priority, SearchText,
            SelectedProjectFilter?.ProjectId, SelectedProjectFilter?.OnlyUnassigned == true, SelectedReviewFilter.Decision, search));

        var matching = FileListOrdering.Sort(query, f => f.Model, FileSort).ToList();
        MatchingFilesCount = matching.Count;
        foreach (var item in matching.Take(2000))
            Files.Add(item);

        OnPropertyChanged(nameof(FilesDisplayText));
        HasVisibleFiles = Files.Count > 0;
        RefreshEmptyListCopy();
        UpdateSelectionStats();
        ActionVM.ApplySelectedCommand?.NotifyCanExecuteChanged();
    }

    private void RebuildCategories()
    {
        RefreshPresentation();
        Categories.Clear();
        var all = new CategoryCountViewModel(FileCategory.All)
        {
            Count = _allItems.Count,
            TotalBytes = _allItems.Sum(i => i.SizeBytes),
            IsSelected = SelectedCategory == FileCategory.All
        };
        Categories.Add(all);

        foreach (var group in _allItems
                     .GroupBy(i => i.Category)
                     .OrderByDescending(g => g.Sum(x => x.SizeBytes)))
        {
            Categories.Add(new CategoryCountViewModel(group.Key)
            {
                Count = group.Count(),
                TotalBytes = group.Sum(x => x.SizeBytes),
                IsSelected = SelectedCategory == group.Key
            });

        }

        DocumentsCount = _allItems.Count(i => i.Category == FileCategory.Documents);
        MediaCount = _allItems.Count(i => i.Category == FileCategory.Images || i.Category == FileCategory.Media);
        InstallersCount = _allItems.Count(i => i.Category == FileCategory.Installers);
        ArchivesCount = _allItems.Count(i => i.Category == FileCategory.Old || i.Category == FileCategory.Archives || i.Category == FileCategory.Large || i.Category == FileCategory.Other || i.Category == FileCategory.Duplicates || i.Category == FileCategory.Junk);
        OrganizableTotalCount = OrganizeReadyCount > 0 ? OrganizeReadyCount : _allItems.Count;

        var totalBytes = _allItems.Sum(i => i.SizeBytes);
        if (_allItems.Count == 0)
        {
            HeroHeadline = "Sin archivos en el inventario actual";
            HeroSpaceSummary = ScanVM.LastResult?.IsPartial == true
                ? "Hay zonas omitidas: consulta la cobertura del análisis"
                : "Revisa el alcance seleccionado y sus resultados";
        }
        else
        {
            HeroHeadline = $"{_allItems.Count} archivos analizados";
            HeroSpaceSummary = $"{ClassificationService.FormatBytes(totalBytes)} analizados · organizar dentro del disco no libera espacio";
        }


    }

    private void UpdateSelectionStats()
    {
        var selected = _allItems.Where(f => f.IsSelected).ToList();
        SelectedCount = selected.Count;
        var visible = Files.ToHashSet();
        HiddenSelectedCount = selected.Count(f => !visible.Contains(f));
        OnPropertyChanged(nameof(SelectionCaption));
        HasSelection = selected.Count > 0;
        MoveToExistingFolderCommand.NotifyCanExecuteChanged();
        SelectedSizeText = selected.Count == 0
            ? OrganizeReadyCount > 0
                ? "sin marcas · Organizar (Ctrl+O) o elige archivos"
                : "sin marcas · marca archivos o usa Seguras"
            : ClassificationService.FormatBytes(selected.Sum(s => s.SizeBytes));
        RefreshListFooterOrganizeVisible();
        ActionVM.ApplySelectedCommand?.NotifyCanExecuteChanged();
        ActionVM.NotifyTrashSelectionChanged();
    }

    private void NotifyActionCommands()
    {
        SettingsVM.SetRecoveryWorkspaceBusy(ScanVM.IsBusy || ActionVM.IsExecuting);
        OnPropertyChanged(nameof(ShowInventoryReviewNotice));
        SelectWindowsFolderAndScanCommand.NotifyCanExecuteChanged();
        ScanVM.ScanCommand.NotifyCanExecuteChanged();
        ActionVM.ApplySelectedCommand?.NotifyCanExecuteChanged();
        ActionVM.ApplySafeCommand?.NotifyCanExecuteChanged();
        ActionVM.NotifyTrashSelectionChanged();
        ActionVM.DryRunSafeCommand?.NotifyCanExecuteChanged();
        ActionVM.UndoCommand?.NotifyCanExecuteChanged();
        
        ActionVM.OrganizeFolderCommand?.NotifyCanExecuteChanged();
        CreateFolderAndMoveCommand.NotifyCanExecuteChanged();
        MoveToExistingFolderCommand.NotifyCanExecuteChanged();
        MoveFileToExistingFolderCommand.NotifyCanExecuteChanged();
        KeepFileCommand.NotifyCanExecuteChanged();
        ProtectFileCommand.NotifyCanExecuteChanged();
        ReviewLaterCommand.NotifyCanExecuteChanged();
        SelectAllVisibleCommand.NotifyCanExecuteChanged();
        SelectSafeVisibleCommand.NotifyCanExecuteChanged();
        SelectNoneCommand.NotifyCanExecuteChanged();
        UnselectHiddenCommand.NotifyCanExecuteChanged();
        BrowseFolderCommand.NotifyCanExecuteChanged();
        PreviewMapFileCommand.NotifyCanExecuteChanged();
        ResetFileDecisionCommand.NotifyCanExecuteChanged();
        AssignProjectCommand.NotifyCanExecuteChanged();
    }

    private static string GetDefaultDownloadsPath()
    {
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

        return Directory.Exists(downloads)
            ? downloads
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }


    public void Receive(FolderChangedMessage message)
    {
        ApplyFolderBranding(message.FolderPath ?? ScanVM.FolderPath, announceReady: false);
    }

    public void Receive(FolderSelectedMessage message)
    {
        _scanPresentationActive = false;
        ChangesVM.Reset();
        HasScanResults = false;
        SummaryCards.Clear();
        Files.Clear();
        _allItems = [];
        UpdateSelectionStats();
        RefreshPresentation();
        HeroHeadline = "Carpeta lista para analizar";
        ProjectsVM.RefreshFiles();
        OrganizeReadyCount = 0;
        OrganizeButtonText = "Organizar carpeta";
        OrganizeHintText = string.Empty;
        OrganizeCtaVisible = true;
        LastResultText = string.Empty;
        OpenFolderButtonText = "Abrir carpeta";
        SummaryText = "Listo · escanea y organiza";
        UpdateSafeCta();
        ApplyFolderBranding(message.FolderPath, announceReady: false);
        RefreshEmptyListCopy();
        StatusText = message.StatusOverride
                     ?? $"Carpeta «{ScanVM.FolderDisplayName}» lista. Escanear (Ctrl+E) → Organizar (Ctrl+O).";
        NotifyActionCommands();
    }

    public void Receive(ScanStartedMessage message)
    {
        _scanPresentationActive = true;
        ChangesVM.Reset();
        Files.Clear();
        _allItems.Clear();
        UpdateSelectionStats();
        RefreshPresentation();
        HeroHeadline = "Analizando archivos…";
        ProjectsVM.RefreshFiles();
        HasScanResults = false;
        StatusText = $"Escaneando «{message.FolderDisplayName}» · solo lectura · luego Organizar (Ctrl+O).";
        LastResultText = string.Empty;
        WindowTitleText = string.IsNullOrEmpty(message.FolderDisplayName)
            ? "StarvingDisk — trabajando…"
            : $"StarvingDisk — {message.FolderDisplayName} · trabajando…";
        NotifyActionCommands();
    }

    public void Receive(ScanCompletedMessage message)
    {
        ChangesVM.Observe(message.Result);
        var mutable = message.Files;
        var result = message.Result;

        _allItems = mutable
            .OrderByDescending(f => f.IsSafeSuggestion)
            .ThenByDescending(f => f.SizeBytes)
            .Select(f => new FileItemViewModel(f))
            .ToList();

        foreach (var item in _allItems)
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileItemViewModel.IsSelected))
                    UpdateSelectionStats();
            };

        ProjectsVM.RefreshFiles();
        RebuildCategories();
        SelectedCategory = FileCategory.All;
        ApplyFilter();
        UpdateSelectionStats();
        HasScanResults = true;
        RebuildSummaryCards();
        UpdateSafeCta();
        SettingsVM.ShowSummaryView = _settings.PreferSummaryView;
        if (HasScanResults)
            UpdateSafeCta();
        else
            ApplyFolderBranding(ScanVM.FolderPath, announceReady: false);
        NotifyActionCommands();

        if (result.IncludesSubfolders || result.IsPartial)
        {
            SummaryText = ScanVM.CoverageText;
            StatusText = ScanVM.CoverageText + " · " + ScanVM.OmissionText;
            WindowTitleText = $"StarvingDisk — {ScanVM.FolderDisplayName} · {(result.IncludesSubfolders ? "inventario" : "cobertura parcial")}";
            _trayTooltip?.Invoke($"StarvingDisk · {result.TotalFiles} archivos analizados");
            return;
        }

        var safePreview = _impactService.Build(_allItems.Select(i => i.Model), safeOnly: true);
        var installedHits = _allItems.Count(i => i.Reason.StartsWith("Ya instalado", StringComparison.OrdinalIgnoreCase));
        var crossHits = _allItems.Count(i => i.Reason.StartsWith("Ya existe fuera", StringComparison.OrdinalIgnoreCase));
        var ocrHits = _allItems.Count(i => i.Reason.StartsWith("OCR:", StringComparison.OrdinalIgnoreCase));

        var folderName = ScanVM.FolderDisplayName;

        if (result.TotalFiles == 0)
        {
            SummaryText = "Sin archivos en el alcance analizado";
            StatusText =
                $"No se encontraron archivos en el primer nivel de «{folderName}». " +
                "Las subcarpetas quedan fuera de este análisis. Puedes abrir la carpeta o ampliar el alcance.";
        }
        else
        {
            var orgPart = OrganizeReadyCount > 0
                ? $" · {OrganizeReadyCount} a organizar"
                : "";
            SummaryText =
                $"{result.TotalFiles} archivos · {ClassificationService.FormatBytes(result.TotalBytes)}" +
                orgPart +
                $" · {result.Duration.TotalSeconds:0.0}s";
            var nextStep = OrganizeReadyCount > 0 && safePreview.BytesLiberable == 0
                ? " · siguiente: Organizar carpeta (Ctrl+O)"
                : OrganizeReadyCount > 0 && safePreview.BytesLiberable > 0
                    ? " · siguiente: Organizar (Ctrl+O) o Revisar limpieza"
                    : safePreview.BytesLiberable > 0
                        ? " · siguiente: Revisar limpieza"
                        : "";
            var orgLead = OrganizeReadyCount > 0
                ? OrganizeReadyCount == 1
                    ? "1 a organizar · "
                    : $"{OrganizeReadyCount} a organizar · "
                : "";
            StatusText =
                $"Escaneo listo · «{folderName}» · " +
                orgLead +
                $"{ClassificationService.FormatBytes(safePreview.BytesLiberable)} propuestos para papelera · " +
                $"{safePreview.ProtectedCount} protegidos" +
                (installedHits + crossHits + ocrHits > 0
                    ? $" · inteligencia: {installedHits} instalados · {crossHits} dups · {ocrHits} OCR"
                    : "") +
                nextStep;
        }

        _trayTooltip?.Invoke(
            result.TotalFiles == 0
                ? $"StarvingDisk · {folderName} · sin archivos en el alcance"
                : OrganizeReadyCount > 0
                    ? $"StarvingDisk · {OrganizeReadyCount} a organizar"
                    : $"StarvingDisk · {ClassificationService.FormatBytes(safePreview.BytesLiberable)} propuestos para papelera");
    }

    public void ReceiveActionCompleted(StarvingDisk.Messages.ActionCompletedMessage m)
    {
        ScanVM.IsBusy = false;
        ScanVM.BusyText = string.Empty;
        ScanVM.IsProgressIndeterminate = true;
        ScanVM.ProgressValue = 0;
        
        if (m.Cancelled && m.SuccessCount == 0 && m.FailedCount == 0)
        {
            if (!string.IsNullOrWhiteSpace(m.StatusText)) StatusText = m.StatusText;
            NotifyActionCommands();
            return;
        }

        foreach (var item in m.ProcessedItems)
        {
            if (!File.Exists(item.FullPath))
                _allItems.Remove(item);
        }

        RebuildCategories();
        ApplyFilter();
        UpdateSelectionStats();
        RebuildSummaryCards();
        UpdateSafeCta();
        NotifyActionCommands();

        if (!string.IsNullOrEmpty(m.StatusText))
            StatusText = m.StatusText;
            
        if (!string.IsNullOrEmpty(m.SummaryText))
            SummaryText = m.SummaryText;
        else 
        {
            var remainingBytes = _allItems.Sum(i => i.SizeBytes);
            SummaryText = _allItems.Count == 0
                ? "Sin archivos en el inventario actual · consulta el resultado de la operación en Actividad"
                : $"{_allItems.Count} archivos en el inventario · {ClassificationService.FormatBytes(remainingBytes)}" +
                  (OrganizeReadyCount > 0 ? $" · {OrganizeReadyCount} a organizar" : "");
        }

        if (m.WasSafeBatch && m.SuccessCount > 0 && _allItems.Count > 0)
        {
            SettingsVM.ShowSummaryView = true;
        }
        else if (m.SuccessCount > 0 && _allItems.Count == 0)
        {
            SettingsVM.ShowSummaryView = true;
        }

        if (!string.IsNullOrEmpty(m.TrayTooltip))
            _trayTooltip?.Invoke(m.TrayTooltip);

        if (!string.IsNullOrEmpty(m.BalloonTitle) && !string.IsNullOrEmpty(m.BalloonText))
            _probeBalloon?.Invoke(m.BalloonTitle, m.BalloonText);
            
        // If it was just an undo action that updated state, it shouldn't have status override
    }

}
