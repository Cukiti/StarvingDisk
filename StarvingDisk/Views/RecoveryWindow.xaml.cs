using System.Windows;
using StarvingDisk.ViewModels;

namespace StarvingDisk.Views;

public partial class RecoveryWindow : Window
{
    public RecoveryWindow(RecoveryViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Loaded += async (_, _) => await model.RefreshAsync();
        Closed += (_, _) => model.Dispose();
    }
}
