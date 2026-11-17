using CommunityToolkit.Mvvm.ComponentModel;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class CategoryCountViewModel : ObservableObject
{
    public FileCategory Category { get; }

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private long _totalBytes;

    [ObservableProperty]
    private bool _isSelected;

    public CategoryCountViewModel(FileCategory category)
    {
        Category = category;
    }

    public string Name => ClassificationService.CategoryDisplayName(Category);
    public string SizeText => ClassificationService.FormatBytes(TotalBytes);
    public string Display => Category == FileCategory.All
        ? $"{Name} ({Count})"
        : $"{Name}  ·  {Count}  ·  {SizeText}";

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(Display));
    partial void OnTotalBytesChanged(long value)
    {
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(Display));
    }
}
