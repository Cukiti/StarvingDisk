using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Models;
using StarvingDisk.Services;
using System.IO;
using System.Text.Json;

namespace StarvingDisk.ViewModels;

public partial class SettingsViewModel : ObservableRecipient
{
    private readonly SettingsStore _settingsStore;
    private AppSettings _settings;
    private readonly Action _closeForRestart;
    [ObservableProperty] private string _persistenceMessage = string.Empty;
    public bool HasPersistenceIssue => !string.IsNullOrEmpty(PersistenceMessage);
    public bool ShowPersistenceNotice => HasPersistenceIssue && !RestartRequired;
    public string SettingsFilePath => _settingsStore.FilePath;
    partial void OnPersistenceMessageChanged(string value)
    { OnPropertyChanged(nameof(HasPersistenceIssue)); OnPropertyChanged(nameof(ShowPersistenceNotice)); ReviewSettingsBackupCommand.NotifyCanExecuteChanged(); }

    public IReadOnlyList<ThemeOption> ThemeOptions { get; } =
    [new(AppTheme.System, "Usar tema del sistema"), new(AppTheme.Light, "Claro"), new(AppTheme.Dark, "Oscuro")];

    [ObservableProperty]
    private AppTheme _theme;

    [ObservableProperty]
    private bool _animationsEnabled;

    [ObservableProperty]
    private bool _closeToTray;

    [ObservableProperty]
    private bool _weeklyReminderEnabled;

    [ObservableProperty]
    private bool _showSummaryView;

    [ObservableProperty]
    private int _protectRecentDays;

    [ObservableProperty]
    private string _whitelistText = string.Empty;

    [ObservableProperty]
    private bool _detectInstalledSoftware;

    [ObservableProperty]
    private bool _detectCrossFolderDuplicates;

    [ObservableProperty]
    private bool _enableOcrHints;

    [ObservableProperty]
    private bool _backgroundProbeEnabled;

    [ObservableProperty]
    private bool _explorerContextMenuEnabled;

    [ObservableProperty]
    private bool _startWithWindows;

    public SettingsViewModel(SettingsStore settingsStore, Action? closeForRestart = null)
    {
        _settingsStore = settingsStore;
        _closeForRestart = closeForRestart ?? (() => System.Windows.Application.Current?.Shutdown());
        _settings = _settingsStore.Load();
        PersistenceMessage = _settingsStore.ReadError ?? string.Empty;

        _theme = Enum.IsDefined(_settings.Theme) ? _settings.Theme : AppTheme.System;
        _animationsEnabled = _settings.AnimationsEnabled;

        _closeToTray = _settings.CloseToTray;
        _weeklyReminderEnabled = _settings.WeeklyReminderEnabled;
        _showSummaryView = _settings.PreferSummaryView;
        _protectRecentDays = _settings.ProtectRecentDays;
        _whitelistText = string.Join(", ", _settings.WhitelistPatterns);
        _detectInstalledSoftware = _settings.DetectInstalledSoftware;
        _detectCrossFolderDuplicates = _settings.DetectCrossFolderDuplicates;
        _enableOcrHints = _settings.EnableOcrHints;
        _backgroundProbeEnabled = _settings.BackgroundProbeEnabled;
        _explorerContextMenuEnabled = _settings.ExplorerContextMenuEnabled || ExplorerContextMenuService.IsRegistered();
        _startWithWindows = _settings.StartWithWindows || StartupWithWindowsService.IsEnabled();
    }

    public bool PersistSettings() => TryPersist(settings =>
    {
        settings.ProtectRecentDays = Math.Clamp(ProtectRecentDays, 0, 365);
        settings.WhitelistPatterns = ParseWhitelist(WhitelistText);
        settings.DetectInstalledSoftware = DetectInstalledSoftware;
        settings.DetectCrossFolderDuplicates = DetectCrossFolderDuplicates;
        settings.EnableOcrHints = EnableOcrHints;
    });

    private bool TryPersist(Action<AppSettings> edit)
    {
        if (RestartRequired) return false;
        try
        {
            _settings = _settingsStore.Update(edit);
            PersistenceMessage = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            PersistenceMessage = "No se guardó el cambio. Se conservan tus ajustes y su respaldo. Revisa el archivo indicado.";
            WeakReferenceMessenger.Default.Send(new StatusMessage(PersistenceMessage));
            return false;
        }
    }

    private static List<string> ParseWhitelist(string text) =>
        text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    partial void OnCloseToTrayChanged(bool value) => TryPersist(s => { s.CloseToTray = value; s.MinimizeToTray = value; });
    partial void OnThemeChanged(AppTheme value) => TryPersist(s => s.Theme = value);
    partial void OnAnimationsEnabledChanged(bool value) => TryPersist(s => s.AnimationsEnabled = value);

    [RelayCommand]
    private void SelectTheme(string value)
    {
        if (Enum.TryParse<AppTheme>(value, out var theme) && Enum.IsDefined(theme)) Theme = theme;
    }
    partial void OnWeeklyReminderEnabledChanged(bool value) => TryPersist(s => s.WeeklyReminderEnabled = value);
    partial void OnShowSummaryViewChanged(bool value) => TryPersist(s => s.PreferSummaryView = value);
    partial void OnProtectRecentDaysChanged(int value)
    {
        if (value != Math.Clamp(value, 0, 365))
        {
            ProtectRecentDays = Math.Clamp(value, 0, 365);
            return;
        }
        TryPersist(s => s.ProtectRecentDays = value);
    }
    
    partial void OnStartWithWindowsChanged(bool value)
    {
        if (RestartRequired) return;
        try
        {
            StartupWithWindowsService.SetEnabled(value);
            if (!TryPersist(s => s.StartWithWindows = value)) return;
            WeakReferenceMessenger.Default.Send(new StatusMessage(value 
                ? "Inicio con Windows · arranque en bandeja · listo para sondear y Organizar."
                : "Inicio con Windows desactivado."));
        }
        catch (Exception ex)
        {
            _startWithWindows = StartupWithWindowsService.IsEnabled();
            OnPropertyChanged(nameof(StartWithWindows));
            WeakReferenceMessenger.Default.Send(new StatusMessage($"No se pudo cambiar el inicio con Windows: {ex.Message}"));
        }
    }

    partial void OnBackgroundProbeEnabledChanged(bool value)
    {
        if (TryPersist(s => s.BackgroundProbeEnabled = value) && value)
            WeakReferenceMessenger.Default.Send(new ProbeRequestedMessage());
    }

    partial void OnExplorerContextMenuEnabledChanged(bool value)
    {
        if (RestartRequired) return;
        try
        {
            if (value) ExplorerContextMenuService.Register();
            else ExplorerContextMenuService.Unregister();
            if (!TryPersist(s => s.ExplorerContextMenuEnabled = value)) return;
            WeakReferenceMessenger.Default.Send(new StatusMessage(value 
                ? "Menú del Explorador activo · clic derecho → Organizar · vista previa y deshacer."
                : "Menú del Explorador desactivado · puedes reactivarlo aquí cuando quieras."));
        }
        catch (Exception ex)
        {
            _explorerContextMenuEnabled = ExplorerContextMenuService.IsRegistered();
            OnPropertyChanged(nameof(ExplorerContextMenuEnabled));
            WeakReferenceMessenger.Default.Send(new StatusMessage($"No se pudo cambiar el menú contextual: {ex.Message}"));
        }
    }

    [RelayCommand]
    private void SaveProtections()
    {
        if (!PersistSettings()) return;
        WeakReferenceMessenger.Default.Send(new StatusMessage("Ajustes guardados · reescanea (Ctrl+E) · Organizar no borra · 100% local."));
        if (BackgroundProbeEnabled)
            WeakReferenceMessenger.Default.Send(new ProbeRequestedMessage());
    }
}

public record StatusMessage(string Text);
public record ProbeRequestedMessage();
