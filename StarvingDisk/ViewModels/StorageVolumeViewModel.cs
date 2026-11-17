using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public sealed class StorageVolumeViewModel(StorageVolume volume)
{
    public StorageVolume Model { get; } = volume;
    public string RootPath => Model.RootPath;
    public string Name => string.IsNullOrWhiteSpace(Model.Label) ? RootPath : $"{Model.Label} ({RootPath})";
    public string TypeText => RootPath.Length > 3 ? "Volumen montado en carpeta" : Model.Type switch
    {
        DriveType.Removable => "Unidad extraíble",
        DriveType.Fixed => "Unidad local",
        _ => "Tipo de unidad no disponible"
    };
    public bool CanAnalyze => Model.CanAnalyze;
    public double UsedPercentage => Model.UsedPercentage;
    public string CapacityText => Model.CanAnalyze
        ? $"{ClassificationService.FormatBytes(Model.UsedBytes!.Value)} ocupados de {ClassificationService.FormatBytes(Model.TotalBytes!.Value)} · {UsedPercentage:F1}%"
        : "Capacidad no disponible";
    public string AvailableText => Model.CanAnalyze
        ? $"{ClassificationService.FormatBytes(Model.AvailableBytes!.Value)} disponibles para tu usuario"
        : Model.UnavailableReason ?? "Unidad no disponible";
}
