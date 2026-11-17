using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Views;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    [RelayCommand]
    private void CompareDuplicates(FileItemViewModel? file)
    {
        if (file is null || ScanVM.IsBusy || ActionVM.IsExecuting) return;
        var group = DuplicateComparisonViewModel.FindGroup(_allItems, file);
        if (group.Count < 2)
        {
            StatusText = "No hay dos copias con referencia verificable de este grupo. Vuelve a analizar la carpeta para compararlas.";
            return;
        }
        using var model = new DuplicateComparisonViewModel(group, file);
        var window = new DuplicateComparisonWindow(model) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }
}
