using System.Windows;
using StarvingDisk.ViewModels;
namespace StarvingDisk.Views;
public partial class BaselineManagerWindow : Window
{
    public BaselineManagerWindow(BaselineManagerViewModel model)
    {
        InitializeComponent(); DataContext = model;
        Loaded += async (_, _) => await model.RefreshAsync();
        model.FolderChosen += Close;
        Closed += (_, _) => { model.FolderChosen -= Close; model.Dispose(); };
    }
}
