using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    private readonly IWindowsFolderResolver _windowsFolders;
    [ObservableProperty] private WindowsFolder? _currentWindowsFolder;
    private bool CanSelectWindowsFolder(WindowsFolder folder) => Enum.IsDefined(folder) && !ScanVM.IsBusy && !ActionVM.IsExecuting;

    [RelayCommand(CanExecute = nameof(CanSelectWindowsFolder))]
    private async Task SelectWindowsFolderAndScanAsync(WindowsFolder folder)
    {
        if (!CanSelectWindowsFolder(folder)) return;
        var path = _windowsFolders.Resolve(folder);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            StatusText = "Esta ubicación de Windows no está disponible. Se conserva la carpeta actual.";
            return;
        }
        ScanVM.SelectFolder(path);
        if (PathsEqual(ScanVM.FolderPath, path)) await ScanVM.ScanCommand.ExecuteAsync(null);
    }
    private void RefreshCurrentWindowsFolder()
    {
        CurrentWindowsFolder = null;
        foreach (var folder in Enum.GetValues<WindowsFolder>())
        {
            var path = _windowsFolders.Resolve(folder);
            if (path is not null && PathsEqual(ScanVM.FolderPath, path)) { CurrentWindowsFolder = folder; return; }
        }
    }
}
