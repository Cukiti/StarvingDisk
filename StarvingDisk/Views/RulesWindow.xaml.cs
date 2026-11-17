using StarvingDisk.ViewModels;

namespace StarvingDisk.Views;

public partial class RulesWindow : System.Windows.Window
{
    public RulesWindow(RulesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += (_, _) =>
        {
            if (Owner?.Icon is not null)
                Icon = Owner.Icon;
        };
    }

    private void Close_Click(object sender, System.Windows.RoutedEventArgs e) => Close();
}
