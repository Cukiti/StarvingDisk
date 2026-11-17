namespace StarvingDisk.Views;

public partial class DiskMapView : System.Windows.Controls.UserControl
{
    public DiskMapView() => InitializeComponent();
    private void OnListSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBox list && list.SelectedItem is not null)
            list.ScrollIntoView(list.SelectedItem);
    }
}
