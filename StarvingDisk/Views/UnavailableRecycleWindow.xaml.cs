using System.Windows;
using StarvingDisk.ViewModels;

namespace StarvingDisk.Views;

internal enum UnavailableRecycleChoice { Cancel, Move, Delete }

public partial class UnavailableRecycleWindow : Window
{
    internal UnavailableRecycleChoice Choice { get; private set; }

    public UnavailableRecycleWindow(IReadOnlyList<FileItemViewModel> files)
    {
        InitializeComponent();
        DataContext = files;
    }

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        Choice = UnavailableRecycleChoice.Move;
        DialogResult = true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Acknowledged.IsChecked != true) return;
        Choice = UnavailableRecycleChoice.Delete;
        DialogResult = true;
    }
}
