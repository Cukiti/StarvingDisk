using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public sealed class FolderUsageViewModel(FolderUsage usage, long analyzedBytes)
{
    public string FullPath => usage.FullPath;
    public string Name => usage.RelativePath == "." ? "Archivos en la raíz" : usage.RelativePath;
    public string SizeText => $"{ClassificationService.FormatBytes(usage.Bytes)} lógicos por ruta · {usage.FileCount} {(usage.FileCount == 1 ? "archivo" : "archivos")}";
    public double Percentage => analyzedBytes > 0 ? usage.Bytes * 100.0 / analyzedBytes : 0;
    public string PercentageText => Percentage is > 0 and < 0.1 ? $"<{0.1:N1}%" : $"{Percentage:N1}%";
}
