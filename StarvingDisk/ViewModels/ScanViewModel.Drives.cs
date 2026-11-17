using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class ScanViewModel
{
    public ObservableCollection<StorageVolumeViewModel> Volumes { get; } = [];
    [ObservableProperty] private bool _isRefreshingDrives;
    [ObservableProperty] private string _driveStatus = "Actualiza para detectar las unidades locales y extraíbles.";
    private readonly DriveDiscoveryService _driveDiscovery;

    [RelayCommand]
    public async Task RefreshDrivesAsync()
    {
        if (IsRefreshingDrives) return;
        IsRefreshingDrives = true;
        DriveStatus = "Consultando las unidades…";
        try
        {
            var volumes = await _driveDiscovery.DiscoverAsync();
            Volumes.Clear();
            foreach (var volume in volumes) Volumes.Add(new StorageVolumeViewModel(volume));
            DriveStatus = volumes.Count == 0 ? "No se detectaron unidades locales compatibles."
                : $"{volumes.Count} unidades · medición actualizada a las {DateTime.Now:HH:mm:ss} · no es espacio recuperable";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Volumes.Clear();
            DriveStatus = "No se pudieron detectar las unidades. Comprueba su conexión y vuelve a actualizar.";
        }
        finally { IsRefreshingDrives = false; }
    }

    [RelayCommand]
    public async Task AnalyzeDriveAsync(StorageVolumeViewModel? volume)
    {
        if (IsBusy || IsRefreshingDrives || volume?.CanAnalyze != true) return;
        var path = volume.RootPath;
        // Re-read readiness: a USB device may have disappeared since the card was displayed.
        await RefreshDrivesAsync();
        if (IsBusy) return;
        if (!Volumes.Any(v => PathsEqual(v.RootPath, path) && v.CanAnalyze) || !Directory.Exists(path))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("La unidad ya no está disponible. Conéctala y actualiza."));
            return;
        }
        SelectFolder(path);
        if (!PathsEqual(FolderPath, path)) return;
        IncludeSubfolders = true;
        await ScanAsync();
    }
}
