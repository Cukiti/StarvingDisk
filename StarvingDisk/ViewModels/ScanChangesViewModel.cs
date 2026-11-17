using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class ScanChangesViewModel(ScanBaselineStore store) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _pending;
    private ScanResult? _current;
    private int _version;
    private bool _disposed;
    private Dictionary<string, FileItem> _files = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FileItem> _changedFiles = new(StringComparer.OrdinalIgnoreCase);
    public event Action<ScanResult, string>? NavigationRequested;
    public event Action<ScanResult>? ReviewRequested;
    public event Action? ManageRequested;
    [ObservableProperty] private bool _navigationEnabled = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private ScanChangesReport _report = ScanChangesReport.Notice("Analiza una carpeta para guardar una referencia local y descubrir qué cambia al volver.");
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public BaselineManagerViewModel CreateReferenceManager() => new(store);
    public void ReferenceForgotten(string key)
    {
        if (_disposed || _current is null || !string.Equals(store.ReferenceKey(_current.FolderPath, _current.IncludesSubfolders), key, StringComparison.OrdinalIgnoreCase)) return;
        _version++; _pending?.Cancel(); _pending?.Dispose(); _pending = null;
        _files.Clear(); _changedFiles.Clear();
        Report = ScanChangesReport.Notice("Referencia local olvidada. El próximo análisis comparable guardará una nueva; tus archivos no se han modificado.");
        IsBusy = false;
    }
    public string Scope => _current is null ? "Sin análisis" : (_current.IncludesSubfolders ? "Con subcarpetas" : "Solo primer nivel") + " · " + _current.FolderPath;
    public string Counts => Report.Compared ? $"{Report.Added} {(Report.Added == 1 ? "nuevo" : "nuevos")} · {Report.Modified} con metadatos cambiados · {Report.NotSeen} {(Report.NotSeen == 1 ? "ya no aparece" : "ya no aparecen")}" : "Sin comparación disponible";
    public string Delta => !Report.Compared ? "" : "Variación de tamaño lógico por rutas: " + (Report.LogicalDelta < 0 ? "−" : "+") + ClassificationService.FormatBytes(Math.Abs(Report.LogicalDelta)) + ". No es espacio recuperado.";
    public string Reference => Report.PreviousUtc is { } date ? "Respecto al análisis del " + date.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "";
    public string Samples => Report.Added + Report.Modified + Report.NotSeen > Report.Changes.Count
        ? $"Se muestran {Report.Changes.Count} cambios de mayor tamaño." : "";
    public bool HasChanges => Report.Changes.Count > 0;
    public bool HasGrowth => Report.Growth.Count > 0;
    public bool ShowNoChanges => Report.Compared && !HasChanges;
    partial void OnReportChanged(ScanChangesReport value)
    { foreach (var name in new[] { nameof(Counts), nameof(Delta), nameof(Reference), nameof(Samples), nameof(HasChanges), nameof(HasGrowth), nameof(ShowNoChanges) }) OnPropertyChanged(name); NotifyNavigation(); }
    partial void OnIsBusyChanged(bool value) { ForgetCommand.NotifyCanExecuteChanged(); NotifyNavigation(); }
    partial void OnNavigationEnabledChanged(bool value) => NotifyNavigation();
    private void NotifyNavigation() { InspectCommand.NotifyCanExecuteChanged(); ExploreCommand.NotifyCanExecuteChanged(); ReviewChangesCommand.NotifyCanExecuteChanged(); ManageReferencesCommand.NotifyCanExecuteChanged(); }
    private bool CanManageReferences() => !_disposed && NavigationEnabled && !IsBusy;
    [RelayCommand(CanExecute = nameof(CanManageReferences))]
    private void ManageReferences() { if (CanManageReferences()) ManageRequested?.Invoke(); }
    public void Observe(ScanResult scan)
    {
        if (_disposed) return;
        Reset(); _current = scan; OnPropertyChanged(nameof(Scope)); ForgetCommand.NotifyCanExecuteChanged();
        _pending = new CancellationTokenSource();
        PendingLoad = LoadAsync(scan, _version, _pending.Token);
    }
    private async Task LoadAsync(ScanResult scan, int version, CancellationToken token)
    {
        IsBusy = true;
        try
        {
            var result = await store.ObserveAsync(scan, token);
            var files = await Task.Run(() =>
            {
                var indexed = new Dictionary<string, FileItem>(StringComparer.OrdinalIgnoreCase);
                if (result.Compared) foreach (var file in scan.Files)
                { token.ThrowIfCancellationRequested(); indexed.TryAdd(System.IO.Path.GetFullPath(file.FullPath), file); }
                var changed = new Dictionary<string, FileItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var relative in result.CurrentChangedPaths)
                {
                    token.ThrowIfCancellationRequested();
                    var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(scan.FolderPath, relative));
                    if (indexed.TryGetValue(full, out var file)) changed.TryAdd(full, file);
                }
                return (Indexed: indexed, Changed: changed);
            }, token);
            if (!_disposed && !token.IsCancellationRequested && version == _version) { _files = files.Indexed; _changedFiles = files.Changed; Report = result; NotifyNavigation(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException)
        { if (!_disposed && version == _version) Report = ScanChangesReport.Notice("No se pudo leer o actualizar la referencia local. Se conservan los datos existentes; puedes olvidar esta referencia y volver a analizar."); }
        finally { if (!_disposed && version == _version) IsBusy = false; }
    }
    public void Reset()
    {
        _version++; _pending?.Cancel(); _pending?.Dispose(); _pending = null; _current = null;
        _files.Clear();
        _changedFiles.Clear();
        Report = ScanChangesReport.Notice("Analiza una carpeta para comparar con su última referencia completa.");
        IsBusy = false; OnPropertyChanged(nameof(Scope)); ForgetCommand.NotifyCanExecuteChanged();
    }
    public bool HasCurrentChange(FileItem file) => !_disposed && !IsBusy && Report.Compared &&
        _changedFiles.TryGetValue(file.FullPath, out var current) && ReferenceEquals(file, current);
    private bool CanReviewChanges() => !_disposed && NavigationEnabled && !IsBusy && Report.Compared && _changedFiles.Count > 0 && _current is not null;
    [RelayCommand(CanExecute = nameof(CanReviewChanges))]
    private void ReviewChanges()
    { if (CanReviewChanges() && _current is { } scan) ReviewRequested?.Invoke(scan); }
    private string? Resolve(string relative, bool allowRoot = false)
    {
        if (_current is null || string.IsNullOrWhiteSpace(relative)) return null;
        try
        {
            var root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(_current.FolderPath));
            if (relative == "." && allowRoot) return root;
            if (System.IO.Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split('\\', '/').Any(p => p is "." or ".." or "")) return null;
            var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
            var prefix = System.IO.Path.EndsInDirectorySeparator(root) ? root : root + System.IO.Path.DirectorySeparatorChar;
            return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or NotSupportedException) { return null; }
    }
    private bool CanInspect(ScanChange? change) => !_disposed && NavigationEnabled && !IsBusy && Report.Compared && change?.HasCurrentFile == true &&
        Report.Changes.Any(c => ReferenceEquals(c, change)) && Resolve(change.RelativePath) is { } full && _files.ContainsKey(full);
    [RelayCommand(CanExecute = nameof(CanInspect))]
    private void Inspect(ScanChange? change)
    {
        if (CanInspect(change) && _current is { } scan && Resolve(change!.RelativePath) is { } full) NavigationRequested?.Invoke(scan, full);
    }
    private bool CanExplore(FolderGrowth? growth)
    {
        if (_disposed || !NavigationEnabled || IsBusy || !Report.Compared || growth is null || !Report.Growth.Any(g => ReferenceEquals(g, growth))) return false;
        if (Resolve(growth.InventoryPath, allowRoot: true) is not { } full) return false;
        var prefix = System.IO.Path.EndsInDirectorySeparator(full) ? full : full + System.IO.Path.DirectorySeparatorChar;
        return _files.Keys.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
    [RelayCommand(CanExecute = nameof(CanExplore))]
    private void Explore(FolderGrowth? growth)
    {
        if (CanExplore(growth) && _current is { } scan && Resolve(growth!.InventoryPath, allowRoot: true) is { } full) NavigationRequested?.Invoke(scan, full);
    }
    private bool CanForget() => _current is not null && !IsBusy && !_disposed;
    [RelayCommand(CanExecute = nameof(CanForget))]
    private async Task ForgetAsync()
    {
        if (!CanForget() || _current is not { } scan) return;
        var version = _version;
        var token = _pending?.Token ?? CancellationToken.None;
        IsBusy = true;
        try
        {
            await store.ForgetAsync(scan.FolderPath, scan.IncludesSubfolders, token);
            if (!_disposed && version == _version) Report = ScanChangesReport.Notice("Referencia local olvidada para esta carpeta y alcance. Tus archivos no se han modificado. El próximo análisis guardará una referencia nueva.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        { if (!_disposed && version == _version) Report = ScanChangesReport.Notice("No se pudo olvidar la referencia local. Tus archivos no se han modificado."); }
        finally { if (!_disposed && version == _version) IsBusy = false; }
    }
    public void Dispose() { if (_disposed) return; Reset(); _disposed = true; NavigationRequested = null; ReviewRequested = null; ManageRequested = null; }
}
