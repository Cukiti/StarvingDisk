using CommunityToolkit.Mvvm.Input;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    private void NavigateFromChanges(StarvingDisk.Models.ScanResult scan, string path)
    {
        if (ScanVM.IsBusy || ActionVM.IsExecuting || !HasScanResults || !ReferenceEquals(scan, ScanVM.LastResult)) return;
        MapVM.Reload(_allItems, scan.FolderPath, scan);
        if (!MapVM.TryNavigateTo(path))
        { StatusText = "La ruta ya no está disponible en este inventario. Vuelve a analizar para actualizarla."; return; }
        ActiveSection = "DiskMap";
        StatusText = "Revisando una novedad del último análisis · tus archivos y la selección de limpieza no se han modificado.";
    }
    private bool _batchingSelection;
    public DiskMapViewModel MapVM { get; } = new();

    [RelayCommand]
    private void ShowDiskMap() => ActiveSection = "DiskMap";

    private bool CanPreviewMapFile() => MapVM.SelectedFile?.CanApply == true && !ScanVM.IsBusy;

    [RelayCommand(CanExecute = nameof(CanPreviewMapFile))]
    private void PreviewMapFile()
    {
        var file = MapVM.SelectedFile;
        if (file is null || !file.CanApply || ScanVM.IsBusy) return;
        _batchingSelection = true;
        try { foreach (var item in _allItems) item.IsSelected = ReferenceEquals(item, file); }
        finally { _batchingSelection = false; }
        UpdateSelectionStats();
        if (ActionVM.ApplySelectedCommand.CanExecute(null)) ActionVM.ApplySelectedCommand.Execute(null);
    }
}
