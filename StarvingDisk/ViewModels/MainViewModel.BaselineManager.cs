using CommunityToolkit.Mvvm.Input;
using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Views;
namespace StarvingDisk.ViewModels;
public partial class MainViewModel
{
    [RelayCommand]
    private void ManageBaselines()
    {
        if (ScanVM.IsBusy || ActionVM.IsExecuting || ChangesVM.IsBusy) return;
        using var model = ChangesVM.CreateReferenceManager();
        model.ReferenceForgotten += entry => ChangesVM.ReferenceForgotten(entry.Key);
        model.FolderSelectionRequested += ChooseBaselineFolder;
        var window = new BaselineManagerWindow(model) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }

    internal bool ChooseBaselineFolder(BaselineReference reference)
    {
        if (ScanVM.IsBusy || ActionVM.IsExecuting || reference.FolderPath is not { } path ||
            reference.Recursive is not { } recursive || !Path.IsPathFullyQualified(path) || !Directory.Exists(path)) return false;
        ScanVM.SelectFolder(path);
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(ScanVM.FolderPath)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), StringComparison.OrdinalIgnoreCase)) return false;
        ScanVM.IncludeSubfolders = recursive;
        ActiveSection = "Overview";
        StatusText = $"Carpeta de referencia elegida · {(recursive ? "con subcarpetas" : "solo primer nivel")}. Pulsa Analizar para actualizar; no se ha iniciado ningún análisis.";
        return true;
    }
}
