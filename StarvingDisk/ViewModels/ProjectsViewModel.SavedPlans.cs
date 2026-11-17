using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Views;

namespace StarvingDisk.ViewModels;

public partial class ProjectsViewModel
{
    public ObservableCollection<SavedProjectPlan> SavedPlans { get; } = [];
    [ObservableProperty] private SavedProjectPlan? _selectedSavedPlan;
    [ObservableProperty] private string _savedPlansNotice = string.Empty;
    [ObservableProperty] private string _savedPlansIssues = string.Empty;

    [RelayCommand]
    public void RefreshSavedPlans()
    {
        if (IsBusy) return;
        try
        {
            var selectedId = SelectedSavedPlan?.Id;
            var result = _plans.ListSaved(projectId: SelectedProject?.Id);
            SavedPlans.Clear();
            foreach (var plan in result.Plans) SavedPlans.Add(plan);
            SelectedSavedPlan = SavedPlans.FirstOrDefault(p => p.Id == selectedId) ?? SavedPlans.FirstOrDefault();
            SavedPlansNotice = (SavedPlans.Count == 1 ? "1 plan guardado" : $"{SavedPlans.Count} planes guardados") + " (hasta 50 por listado)" +
                (result.IsPartial ? " · listado parcial o con incidencias; revisa los detalles" : "");
            SavedPlansIssues = string.Join(Environment.NewLine, result.Issues);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { SavedPlansNotice = ex.Message; }
    }

    [RelayCommand]
    private void OpenSavedPlan()
    {
        if (IsBusy || SelectedSavedPlan is null) return;
        try
        {
            var plan = _plans.Load(SelectedSavedPlan.Id);
            new ProjectPlanWindow(plan, allowApply: false) { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Status = ex.Message; }
    }

    [RelayCommand]
    private async Task PreparePendingPlanAsync()
    {
        if (IsBusy || SelectedSavedPlan is null) return;
        if (!SelectedSavedPlan.CanPrepare)
        { Status = "El registro no tiene movimientos pendientes. Analiza otra vez para preparar un plan nuevo."; return; }
        try
        {
            var id = SelectedSavedPlan.Id;
            ProjectMovePlan plan;
            try
            {
                IsBusy = true;
                Status = "Comprobando los archivos pendientes… Puedes cancelar esta revisión.";
                using var cts = new CancellationTokenSource();
                _cts = cts;
                plan = await Task.Run(() => _plans.RebuildPending(id, cts.Token));
            }
            finally { _cts = null; IsBusy = false; }
            var paths = plan.Moves.Select(m => m.File.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            await ReviewAndExecuteAsync(plan, Files().Where(f => paths.Contains(f.FullPath)).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
        { Status = ex.Message; }
        finally { RefreshSavedPlans(); }
    }
}
