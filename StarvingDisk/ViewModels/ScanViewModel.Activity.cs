using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class ScanViewModel
{
    // This view model owns and disposes the supplied monitor as well as its default instance.
    private readonly FolderActivityMonitor _activityMonitor;
    private DispatcherTimer? _activityTimer;
    private bool _activityDisposed;
    private bool _activityIncomplete;
    private bool _activityScanning;
    private bool _activityGap;
    private string? _activityRestartError;

    [ObservableProperty]
    private FolderActivityReviewState _activityReviewState;

    public bool ActivityNeedsReview => ActivityReviewState is FolderActivityReviewState.Pending
        or FolderActivityReviewState.Incomplete or FolderActivityReviewState.Interrupted or FolderActivityReviewState.Reconnected;
    public bool ActivityCanOfferRestart => ActivityReviewState == FolderActivityReviewState.Interrupted;
    public string ActivityHeading => ActivityReviewState switch
    {
        FolderActivityReviewState.Pending => "Actividad pendiente de revisar",
        FolderActivityReviewState.Scanning => "Actualizando el análisis…",
        FolderActivityReviewState.Incomplete => "El análisis necesita otra revisión",
        FolderActivityReviewState.Interrupted => "Vigilancia interrumpida",
        FolderActivityReviewState.Reconnected => "Vigilancia reactivada · falta analizar",
        FolderActivityReviewState.Watching => "Vigilancia activa",
        _ => "Vigilancia opcional"
    };

    partial void OnActivityReviewStateChanged(FolderActivityReviewState value)
    {
        OnPropertyChanged(nameof(ActivityNeedsReview));
        OnPropertyChanged(nameof(ActivityHeading));
        OnPropertyChanged(nameof(ActivityCanOfferRestart));
        RefreshActivityCommand.NotifyCanExecuteChanged();
        RestartActivityCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value)
    {
        ScanCommand.NotifyCanExecuteChanged();
        RefreshActivityCommand.NotifyCanExecuteChanged();
        RestartActivityCommand.NotifyCanExecuteChanged();
    }

    private bool CanRefreshActivity() => !_activityDisposed && WatchEnabled && ActivityNeedsReview && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRefreshActivity))]
    private Task RefreshActivityAsync() => CanRefreshActivity() ? ScanAsync() : Task.CompletedTask;

    private bool CanRestartActivity() => !_activityDisposed && WatchEnabled && !IsBusy &&
        (_activityMonitor.State.Failed || _activityRestartError is not null);

    [RelayCommand(CanExecute = nameof(CanRestartActivity))]
    private void RestartActivity()
    {
        if (!CanRestartActivity()) return;
        _activityTimer?.Stop();
        _activityGap = true;
        _activityIncomplete = _activityScanning = false;
        _activityRestartError = null;
        try
        {
            _activityMonitor.Start(FolderPath, IncludeSubfolders);
            StartActivityTimer();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _activityRestartError = $"No se pudo reactivar la vigilancia: {ex.Message}";
        }
        RefreshActivityStatus();
    }

    private void StartActivityTimer()
    {
        if (_activityTimer is null)
        {
            _activityTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _activityTimer.Tick += OnActivityTick;
        }
        _activityTimer.Start();
    }

    [ObservableProperty]
    private bool _watchEnabled;

    [ObservableProperty]
    private string _activityStatus = "Vigilancia desactivada. Actívala para recibir avisos dentro de esta sesión.";

    partial void OnWatchEnabledChanged(bool value)
    {
        _activityTimer?.Stop();
        _activityMonitor.Stop();
        _activityIncomplete = _activityScanning = false;
        _activityGap = false;
        _activityRestartError = null;
        ActivityReviewState = FolderActivityReviewState.Off;
        RefreshActivityCommand.NotifyCanExecuteChanged();
        RestartActivityCommand.NotifyCanExecuteChanged();
        if (!value || _activityDisposed)
        {
            if (value) WatchEnabled = false;
            ActivityStatus = "Vigilancia desactivada. Actívala para recibir avisos dentro de esta sesión.";
            return;
        }
        try
        {
            _activityMonitor.Start(FolderPath, IncludeSubfolders);
            StartActivityTimer();
            RefreshActivityStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            WatchEnabled = false;
            ActivityStatus = $"No se pudo activar la vigilancia: {ex.Message}";
        }
    }

    private void OnActivityTick(object? sender, EventArgs e) => RefreshActivityStatus();

    internal void RefreshActivityStatus()
    {
        if (!WatchEnabled) return;
        var state = _activityMonitor.State;
        var failed = state.Failed || _activityRestartError is not null;
        if (failed) _activityGap = true;
        ActivityReviewState = failed ? FolderActivityReviewState.Interrupted
            : _activityScanning ? FolderActivityReviewState.Scanning
            : _activityIncomplete ? FolderActivityReviewState.Incomplete
            : _activityGap ? FolderActivityReviewState.Reconnected
            : state.HasActivity ? FolderActivityReviewState.Pending : FolderActivityReviewState.Watching;
        ActivityStatus = failed
            ? (_activityRestartError is not null ? _activityRestartError + " " : "Se interrumpió la vigilancia o se perdieron avisos. ") +
                "Pulsa Reactivar vigilancia y después Actualizar análisis para revisar el intervalo sin avisos."
            : _activityScanning
                ? "Análisis en curso. Los avisos recibidos durante el análisis permanecerán pendientes para otra revisión."
            : _activityIncomplete
                ? "El último intento fue parcial, se canceló o no terminó. Se conservan los avisos; consulta Cobertura y detalles y vuelve a analizar cuando sea posible."
            : _activityGap
                ? "La vigilancia vuelve a recibir avisos, pero no cubrió el intervalo de interrupción. Pulsa Actualizar análisis para revisar el estado actual."
            : state.HasActivity
                ? "Hay actividad en la carpeta. Pulsa Actualizar análisis para revisar el estado actual; los avisos no identifican diferencias exactas."
                : $"Vigilando {(IncludeSubfolders ? "con subcarpetas" : "solo el primer nivel")} · sin avisos pendientes. Esto no garantiza que el inventario esté actualizado.";
        if (failed) _activityTimer?.Stop();
        RestartActivityCommand.NotifyCanExecuteChanged();
    }

    internal void CompleteActivityScan(ActivityCheckpoint checkpoint, bool complete)
    {
        if (!WatchEnabled || checkpoint.Session == Guid.Empty || checkpoint.Session != _activityMonitor.Checkpoint().Session) return;
        _activityScanning = false;
        _activityIncomplete = !complete;
        if (complete)
        {
            _activityMonitor.Acknowledge(checkpoint);
            if (_activityMonitor.State.Running && _activityRestartError is null) _activityGap = false;
        }
        RefreshActivityStatus();
    }

    internal ActivityCheckpoint BeginActivityScan()
    {
        var checkpoint = _activityMonitor.Checkpoint();
        _activityScanning = WatchEnabled;
        RefreshActivityStatus();
        return checkpoint;
    }

    public void DisposeActivityMonitor()
    {
        _activityDisposed = true;
        WatchEnabled = false;
        _activityTimer?.Stop();
        if (_activityTimer is not null) _activityTimer.Tick -= OnActivityTick;
        _activityTimer = null;
        _activityMonitor.Dispose();
    }
}
