using System.Windows;
using StarvingDisk.Models;

namespace StarvingDisk.Views;

public partial class ProjectPlanWindow : System.Windows.Window
{
    private readonly ProjectMovePlan _plan;
    private readonly bool _allowApply;
    public ProjectPlanWindow(ProjectMovePlan plan, bool allowApply = true)
    {
        InitializeComponent();
        _plan = plan;
        _allowApply = allowApply;
        DataContext = plan;
        if (plan.Moves.Count == 0 || !allowApply) Reviewed.IsEnabled = false;
        if (!allowApply)
        {
            Title = "Registro guardado del proyecto — StarvingDisk";
            IntroText.Text = "Registro guardado para consulta. Puede haber cambios externos posteriores.";
            LinksWarning.Visibility = Visibility.Collapsed;
            Reviewed.Visibility = Visibility.Collapsed;
            ReadOnlyNote.Visibility = Visibility.Visible;
            ApplyButton.Visibility = Visibility.Collapsed;
            CloseButton.Content = "Cerrar registro";
        }
    }
    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_allowApply && Reviewed.IsChecked == true && _plan.Moves.Count > 0) DialogResult = true;
    }
}
