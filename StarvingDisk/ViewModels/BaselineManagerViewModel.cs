using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class BaselineManagerViewModel(IBaselineCatalogStore store) : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private bool _disposed;
    public ObservableCollection<BaselineReference> References { get; } = [];
    public event Action<BaselineReference>? ReferenceForgotten;
    public event Func<BaselineReference, bool>? FolderSelectionRequested;
    public event Action? FolderChosen;
    [ObservableProperty] private BaselineReference? _selected;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "Actualiza para consultar las referencias locales.";
    public bool HasSelected => Selected is not null;
    partial void OnSelectedChanged(BaselineReference? value) { OnPropertyChanged(nameof(HasSelected)); ForgetSelectedCommand.NotifyCanExecuteChanged(); ChooseFolderCommand.NotifyCanExecuteChanged(); }
    partial void OnIsBusyChanged(bool value) { ForgetSelectedCommand.NotifyCanExecuteChanged(); RefreshCommand.NotifyCanExecuteChanged(); ChooseFolderCommand.NotifyCanExecuteChanged(); }
    private bool CanChooseFolder() => !_disposed && !IsBusy && Selected is { FolderPath.Length: > 0, Recursive: not null, Stamp: not null } entry &&
        References.Any(item => ReferenceEquals(item, entry));

    [RelayCommand(CanExecute = nameof(CanChooseFolder))]
    private void ChooseFolder()
    {
        if (!CanChooseFolder() || Selected is not { } entry) return;
        if (!Directory.Exists(entry.FolderPath))
        {
            Status = "Esta carpeta no existe o no está disponible. La carpeta activa y la referencia se conservan.";
            return;
        }
        if (FolderSelectionRequested?.Invoke(entry) != true)
        {
            Status = "No se pudo elegir la carpeta en este momento. Termina el trabajo actual y vuelve a intentarlo.";
            return;
        }
        Status = "Carpeta y alcance elegidos. Pulsa Analizar cuando quieras actualizar el inventario.";
        FolderChosen?.Invoke();
    }
    private bool CanRefresh() => !_disposed && !IsBusy;
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public async Task RefreshAsync()
    {
        if (!CanRefresh()) return;
        IsBusy = true;
        try { var catalog = await store.ListAsync(_stop.Token); if (!_disposed) Apply(catalog); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
        { if (!_disposed) Status = "No se pudieron consultar las referencias locales. Se conservan los registros existentes."; }
        finally { if (!_disposed) IsBusy = false; else ReferenceForgotten = null; }
    }
    private void Apply(BaselineCatalog catalog)
    {
        References.Clear(); foreach (var entry in catalog.References) References.Add(entry);
        Selected = References.FirstOrDefault(); Status = catalog.Status;
    }
    private bool CanForgetSelected() => !_disposed && !IsBusy && Selected?.CanForget == true && References.Contains(Selected);
    [RelayCommand(CanExecute = nameof(CanForgetSelected))]
    private async Task ForgetSelectedAsync()
    {
        if (!CanForgetSelected() || Selected is not { } entry) return;
        IsBusy = true;
        try
        {
            await store.ForgetReferenceAsync(entry, _stop.Token);
            // A native commit can complete after close/cancellation. The host must still invalidate its reference.
            ReferenceForgotten?.Invoke(entry);
            if (_disposed) return;
            var catalog = await store.ListAsync(_stop.Token);
            if (!_disposed) { Apply(catalog); Status = "Referencia y respaldo olvidados. Los archivos originales no se modificaron. " + catalog.Status; }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
        { if (!_disposed) Status = "No se pudo completar el olvido o la referencia cambió. Actualiza antes de intentarlo otra vez. Los archivos originales no se modificaron."; }
        finally { if (!_disposed) IsBusy = false; else ReferenceForgotten = null; }
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _stop.Cancel(); _stop.Dispose();
        FolderSelectionRequested = null; FolderChosen = null;
        ChooseFolderCommand.NotifyCanExecuteChanged();
        if (!IsBusy) ReferenceForgotten = null;
    }
}
