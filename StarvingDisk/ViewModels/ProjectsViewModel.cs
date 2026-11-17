using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.Views;

namespace StarvingDisk.ViewModels;

public partial class ProjectsViewModel : ObservableObject
{
    private readonly ProjectStore _store;
    private readonly ProjectPlanService _plans;
    private readonly HistoryStore _history;
    private CancellationTokenSource? _cts;
    public event Action<IReadOnlyCollection<string>>? MetadataChanged;
    public event Action<List<FileItemViewModel>>? FilesMoved;
    public event Action? CatalogChanged;
    public ObservableCollection<ProjectDefinition> Projects { get; } = [];
    public ObservableCollection<FileItemViewModel> ProjectFiles { get; } = [];
    public IReadOnlyList<ProjectKind> Kinds { get; } = Enum.GetValues<ProjectKind>();
    public bool HasNoProjects => Projects.Count == 0;
    [ObservableProperty] private ProjectDefinition? _selectedProject;
    [ObservableProperty] private string _newProjectName = string.Empty;
    [ObservableProperty] private ProjectKind _newProjectKind;
    [ObservableProperty] private string _destinationRoot = string.Empty;
    [ObservableProperty] private string _status = "Crea un proyecto y asigna etiquetas sin mover tus archivos.";
    [ObservableProperty] private bool _isBusy;
    public string DestinationHint => SelectedProject is null ? "Selecciona un proyecto" : $"Destino propuesto: {SelectedProject.DestinationRoot}";

    public ProjectsViewModel(ProjectStore store, FileActionService actions, HistoryStore history, ProjectPlanService? plans = null)
    {
        _store = store;
        _plans = plans ?? new ProjectPlanService(actions, store);
        _history = history;
        Reload();
    }

    private static List<FileItemViewModel> Files()
    {
        var message = new RequestFilesMessage();
        WeakReferenceMessenger.Default.Send(message);
        return message.HasReceivedResponse ? message.Response : [];
    }

    private void Reload(Guid? selectedId = null)
    {
        try
        {
            var catalog = _store.Load();
            Projects.Clear();
            foreach (var project in catalog.Projects.OrderBy(p => p.DisplayName)) Projects.Add(project);
            OnPropertyChanged(nameof(HasNoProjects));
            SelectedProject = Projects.FirstOrDefault(p => p.Id == selectedId) ?? Projects.FirstOrDefault();
            RefreshFiles();
            RefreshSavedPlans();
            CatalogChanged?.Invoke();
        }
        catch (InvalidOperationException ex) { Status = ex.Message; }
    }

    partial void OnSelectedProjectChanged(ProjectDefinition? value)
    {
        OnPropertyChanged(nameof(DestinationHint));
        RefreshFiles();
        RefreshSavedPlans();
    }

    public void RefreshFiles()
    {
        ProjectFiles.Clear();
        if (SelectedProject is not null)
            foreach (var file in Files().Where(f => f.Model.ProjectId == SelectedProject.Id).Take(500)) ProjectFiles.Add(file);
    }

    [RelayCommand]
    private void BrowseDestination()
    {
        if (IsBusy) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Carpeta de destino del proyecto" };
        if (dialog.ShowDialog() == true) DestinationRoot = dialog.FolderName;
    }

    [RelayCommand]
    private void SelectProjectFiles()
    {
        if (IsBusy) return;
        foreach (var file in ProjectFiles.Where(f => f.CanSelect)) file.IsSelected = true;
    }

    [RelayCommand]
    private void CreateProject()
    {
        if (IsBusy) return;
        try
        {
            var destination = DestinationRoot;
            if (string.IsNullOrWhiteSpace(destination))
            {
                var name = string.Concat(NewProjectName.Trim().Take(60).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                destination = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "StarvingDisk", "Projects", NewProjectKind.ToString(), name + "-" + Guid.NewGuid().ToString("N")[..8]);
            }
            var project = _store.Create(NewProjectName, NewProjectKind, destination);
            Reload(project.Id);
            NewProjectName = string.Empty;
            DestinationRoot = string.Empty;
            Status = "Proyecto creado. No se han creado carpetas ni movido archivos.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { Status = ex.Message; }
    }

    public void AssignFile(FileItemViewModel file) => Assign([file]);

    private void Assign(List<FileItemViewModel> files)
    {
        if (IsBusy || SelectedProject is null) { Status = "Selecciona un proyecto en la sección Proyectos."; return; }
        if (files.Count == 0) { Status = "Marca archivos en la lista antes de asignar."; return; }
        try
        {
            var paths = files.Select(f => f.FullPath).ToArray();
            _store.Assign(paths, SelectedProject.Id);
            MetadataChanged?.Invoke(paths);
            RefreshFiles();
            Status = $"{paths.Length} etiquetas asignadas a {SelectedProject.DisplayName}. Ningún archivo se ha movido.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { Status = ex.Message; }
    }

    [RelayCommand] private void AssignSelected() => Assign(Files().Where(f => f.IsSelected).ToList());

    [RelayCommand]
    private void UnassignFile(FileItemViewModel? file)
    {
        if (IsBusy || file is null) return;
        try
        {
            _store.Assign([file.FullPath], null);
            MetadataChanged?.Invoke([file.FullPath]);
            RefreshFiles();
            Status = "Etiqueta retirada. El archivo permanece en su ubicación.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Status = ex.Message; }
    }

    [RelayCommand]
    private async Task PlanMovesAsync()
    {
        if (IsBusy || SelectedProject is null) return;
        var selected = Files().Where(f => f.IsSelected && f.Model.ProjectId == SelectedProject.Id).ToList();
        if (selected.Count == 0) { Status = "Marca los archivos del proyecto que deseas incluir en la vista previa."; return; }
        try { await ReviewAndExecuteAsync(_plans.Build(SelectedProject, selected.Select(f => f.Model)), selected); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { Status = ex.Message; }
        finally { RefreshSavedPlans(); }
    }

    private async Task ReviewAndExecuteAsync(ProjectMovePlan plan, List<FileItemViewModel> selected)
    {
        try
        {
            var window = new ProjectPlanWindow(plan) { Owner = System.Windows.Application.Current.MainWindow };
            if (window.ShowDialog() != true) { Status = $"Plan guardado sin ejecutar: {plan.RecordPath}"; return; }
            IsBusy = true;
            _cts = new CancellationTokenSource();
            var progress = new Progress<string>(text => Status = text);
            await Task.Run(() => _plans.Execute(plan, _cts.Token, progress));
            Status = $"{plan.MovedCount} archivos organizados. Organizar dentro del disco no libera espacio. Ctrl+Z deshace durante esta sesión.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or ArgumentException)
        { Status = $"{plan.MovedCount} movidos · {ex.Message}"; }
        finally
        {
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
            if (plan.MovedCount > 0)
            {
                FilesMoved?.Invoke(selected);
                try
                {
                    _history.Add(new CleanupSession
                    {
                        FolderPath = plan.Project.DestinationRoot, MovedCount = plan.MovedCount,
                        BytesMoved = plan.Moves.Where(m => m.Completed).Sum(m => m.File.SizeBytes),
                        Summary = $"Proyecto {plan.Project.DisplayName}: {plan.MovedCount} movidos ({plan.State})"
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Status += $" · No se pudo guardar el historial: {ex.Message}"; }
            }
            RefreshFiles();
        }
    }

    [RelayCommand] private void Cancel() => _cts?.Cancel();
}
