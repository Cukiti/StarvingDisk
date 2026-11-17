using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public sealed partial class ApplicationsViewModel : ObservableObject, IDisposable
{
    private readonly Func<ApplicationReviewInventory> _read;
    private readonly Action<string> _open;
    private readonly Action<string> _copy;
    private readonly ApplicationObservationStore? _history;
    private ApplicationReviewInventory? _inventory;
    private DispatcherTimer? _observationTimer;
    private CancellationTokenSource? _observationSession;

    public ApplicationsViewModel() : this(ApplicationReviewService.Read, OpenSettings,
        text => System.Windows.Clipboard.SetText(text),
        new ApplicationObservationStore(Path.Combine(AppDataPaths.DirectoryPath, "application-observations.json"))) { }

    internal ApplicationsViewModel(Func<ApplicationReviewInventory> read, Action<string> open, Action<string> copy,
        ApplicationObservationStore? history = null)
    {
        _read = read;
        _open = open;
        _copy = copy;
        _history = history;
    }

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private IReadOnlyList<ApplicationReviewItem> _items = [];
    [ObservableProperty] private ApplicationReviewItem? _selected;
    [ObservableProperty] private string _inventoryStatus = "Actualiza para consultar las aplicaciones registradas en Windows.";
    [ObservableProperty] private string _actionStatus = "";
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private bool _observeActivity;
    [ObservableProperty] private bool _showOldestDetectionsFirst;
    [ObservableProperty] private string _observationStatus = "";
    public bool ShowPackageDetails => Selected?.PackageFamily is not null;

    internal Task LoadIfNeededAsync() => _inventory is null && !IsRefreshing ? RefreshCommand.ExecuteAsync(null) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        if (!CanRefresh()) return;
        IsRefreshing = true;
        ActionStatus = "";
        InventoryStatus = "Consultando aplicaciones y procesos visibles…";
        try
        {
            var token = _observationSession?.Token;
            var inventory = await Task.Run(_read);
            _inventory = await IncludeObservationsAsync(inventory, token);
            ApplySearch();
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or COMException or InvalidOperationException)
        {
            _inventory = null;
            Items = [];
            Selected = null;
            InventoryStatus = "Windows no permitió consultar el inventario. Usa Actualizar para reintentar.";
        }
        finally { IsRefreshing = false; }
    }

    partial void OnSearchChanged(string value)
    {
        if (!IsRefreshing) ApplySearch();
    }

    partial void OnShowOldestDetectionsFirstChanged(bool value) => ApplySearch();

    partial void OnObserveActivityChanged(bool value)
    {
        StopObservation();
        ObservationStatus = "";
        if (!value || _history is null) return;
        _observationSession = new CancellationTokenSource();
        _observationTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _observationTimer.Tick += (_, _) => _ = RequestObservationAsync();
        _observationTimer.Start();
        _ = RequestObservationAsync();
    }

    private Task RequestObservationAsync() => !IsRefreshing && RefreshCommand.CanExecute(null)
        ? RefreshCommand.ExecuteAsync(null) : Task.CompletedTask;

    private async Task<ApplicationReviewInventory> IncludeObservationsAsync(ApplicationReviewInventory inventory, CancellationToken? session)
    {
        if (_history is null) return inventory;
        try
        {
            var now = DateTimeOffset.UtcNow;
            var observations = await Task.Run(() => session is { IsCancellationRequested: false } token
                ? _history.Observe(inventory.Items, now, token) : _history.Read(now));
            ObservationStatus = "";
            return inventory with { Items = inventory.Items.Select(item => item with
                { LastObserved = observations.TryGetValue(ApplicationObservationStore.Key(item), out var seen) ? seen : null }).ToArray() };
        }
        catch (OperationCanceledException) { return inventory; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ObservationStatus = "No se pudo consultar o guardar el historial local. Puedes actualizar o borrar el historial para reiniciarlo.";
            return inventory;
        }
    }

    private bool CanClearObservationHistory() => !IsRefreshing && _history is not null;

    [RelayCommand(CanExecute = nameof(CanClearObservationHistory))]
    private async Task ClearObservationHistoryAsync()
    {
        if (!CanClearObservationHistory()) return;
        ObserveActivity = false;
        IsRefreshing = true;
        try
        {
            await Task.Run(_history!.Clear);
            if (_inventory is { } inventory)
            {
                _inventory = inventory with { Items = inventory.Items.Select(item => item with { LastObserved = null }).ToArray() };
                ApplySearch();
            }
            ObservationStatus = "Historial borrado. La observación está desactivada.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ObservationStatus = "Windows no permitió borrar el historial. Puedes volver a intentarlo."; }
        finally { IsRefreshing = false; }
    }

    private void ApplySearch()
    {
        if (_inventory is not { } inventory) return;
        var registration = Selected?.Registration;
        var query = Search.Trim();
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        var visible = query.Length == 0 ? inventory.Items : inventory.Items.Where(item =>
            Matches(item.Name) || Matches(item.Publisher) || Matches(item.Version)).ToArray();
        Items = ShowOldestDetectionsFirst
            ? visible.OrderBy(item => item.LastObserved ?? DateTimeOffset.MaxValue).ToArray() : visible;
        Selected = Items.FirstOrDefault(item => string.Equals(item.Registration, registration, StringComparison.OrdinalIgnoreCase));
        InventoryStatus = $"{Items.Count} de {inventory.Items.Count} aplicaciones" +
            (inventory.Partial ? " · inventario parcial por acceso a Windows" : "");

        bool Matches(string value) => compare.IndexOf(value, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    partial void OnSelectedChanged(ApplicationReviewItem? value)
    {
        ActionStatus = "";
        OnPropertyChanged(nameof(ShowPackageDetails));
        NotifySelectionCommands();
    }

    partial void OnIsRefreshingChanged(bool value)
    {
        NotifySelectionCommands();
        RefreshCommand.NotifyCanExecuteChanged();
        ClearObservationHistoryCommand.NotifyCanExecuteChanged();
    }

    private bool CanRefresh() => !IsRefreshing;

    public void Dispose() => StopObservation();

    private void StopObservation()
    {
        _observationTimer?.Stop();
        _observationTimer = null;
        _observationSession?.Cancel();
        _observationSession?.Dispose();
        _observationSession = null;
    }

    private void NotifySelectionCommands()
    {
        CopyNameCommand.NotifyCanExecuteChanged();
        ReviewInWindowsCommand.NotifyCanExecuteChanged();
        OpenPackageDetailsCommand.NotifyCanExecuteChanged();
    }

    private bool CanReviewSelected() => !IsRefreshing && Selected is { } item && Items.Contains(item);
    private bool CanOpenPackageDetails() => CanReviewSelected() && ShowPackageDetails;

    [RelayCommand(CanExecute = nameof(CanReviewSelected))]
    private void CopyName()
    {
        if (!CanReviewSelected()) return;
        try
        {
            _copy(Selected!.Name);
            ActionStatus = "Nombre copiado. Pégalo en el buscador de Aplicaciones instaladas de Windows.";
        }
        catch (ExternalException) { ActionStatus = "Windows está usando el portapapeles. Puedes buscar el nombre que aparece en la lista."; }
    }

    [RelayCommand(CanExecute = nameof(CanReviewSelected))]
    private void ReviewInWindows()
    {
        if (CanReviewSelected()) Open(ApplicationReviewService.InstalledSettingsUri,
            $"Busca «{Selected!.Name}» en Windows. Comprueba su editor y versión antes de elegir Desinstalar.");
    }

    [RelayCommand(CanExecute = nameof(CanOpenPackageDetails))]
    private void OpenPackageDetails()
    {
        if (CanOpenPackageDetails()) Open(ApplicationReviewService.PackageSettingsUri(Selected!.PackageFamily!),
            $"Comprueba los detalles de «{Selected.Name}» en Windows.");
    }

    private void Open(string uri, string status)
    {
        try { _open(uri); ActionStatus = status; }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        { ActionStatus = "No se pudo abrir Configuración. En Windows ve a Configuración → Aplicaciones → Aplicaciones instaladas."; }
    }

    private static void OpenSettings(string uri)
    {
        using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }
}
