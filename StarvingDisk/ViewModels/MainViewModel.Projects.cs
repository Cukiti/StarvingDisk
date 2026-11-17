using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    private readonly ProjectStore _projects;
    public ProjectsViewModel ProjectsVM { get; }
    private static readonly ProjectFilterOption AllProjectsFilter = new("Todos los proyectos");
    private static readonly ProjectFilterOption UnassignedProjectFilter = new("Sin proyecto", OnlyUnassigned: true);
    public ObservableCollection<ProjectFilterOption> ProjectFilters { get; } = [AllProjectsFilter, UnassignedProjectFilter];
    [ObservableProperty] private ProjectFilterOption? _selectedProjectFilter = AllProjectsFilter;

    partial void OnSelectedProjectFilterChanged(ProjectFilterOption? value) => ApplyFilter();

    private void RefreshProjectFilters()
    {
        var previous = SelectedProjectFilter;
        ProjectFilters.Clear();
        ProjectFilters.Add(AllProjectsFilter);
        ProjectFilters.Add(UnassignedProjectFilter);
        foreach (var project in ProjectsVM.Projects) ProjectFilters.Add(new(project.DisplayName, project.Id));
        SelectedProjectFilter = ProjectFilters.FirstOrDefault(p => p.ProjectId == previous?.ProjectId &&
            p.OnlyUnassigned == previous?.OnlyUnassigned) ?? AllProjectsFilter;
        ApplyFilter();
    }

    [RelayCommand]
    private void ShowProjects()
    {
        ProjectsVM.RefreshFiles();
        ActiveSection = "Projects";
    }

    [RelayCommand(CanExecute = nameof(CanReviewFile))]
    private void AssignProject(FileItemViewModel? file)
    {
        if (file is null || ScanVM.IsBusy) return;
        if (ProjectsVM.SelectedProject is null)
        {
            ShowProjects();
            StatusText = "Crea o selecciona un proyecto para asignar la etiqueta.";
            return;
        }
        ProjectsVM.AssignFile(file);
        StatusText = ProjectsVM.Status;
    }

    private void RefreshProjectMetadata(IReadOnlyCollection<string> paths)
    {
        try
        {
            var selected = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var catalog = _projects.Load();
            var settings = _settingsStore.LoadForAction();
            var decisions = _filePreferences.Load();
            foreach (var item in _allItems.Where(f => selected.Contains(f.FullPath)))
            {
                item.Model.ProjectId = null;
                item.Model.ProjectName = null;
                new ClassificationService().Classify([item.Model], settings.Rules);
                new ProtectionService().Apply([item.Model], settings);
                FileDecisionService.Apply([item.Model], decisions);
                ProjectStore.Apply([item.Model], catalog);
                item.Refresh();
            }
            RebuildCategories();
            ApplyFilter();
            RebuildSummaryCards();
            UpdateSafeCta();
            NotifyActionCommands();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { StatusText = $"Etiqueta guardada; vuelve a analizar para actualizar la vista: {ex.Message}"; }
    }
}
