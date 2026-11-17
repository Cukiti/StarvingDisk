using System.Windows;
using StarvingDisk.ViewModels;

namespace StarvingDisk.Views;

public partial class DuplicateComparisonWindow : Window
{
    public DuplicateComparisonWindow(DuplicateComparisonViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Loaded += (_, _) => model.Start();
        Closed += (_, _) => model.Dispose();
    }
}
