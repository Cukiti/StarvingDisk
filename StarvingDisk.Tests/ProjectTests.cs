using System.IO;
using System.Text.Json;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private (ProjectStore Store, FilePreferenceStore Preferences, FileActionService Actions,
        ProjectPlanService Plans, ProjectDefinition Project) ProjectContext()
    {
        var store = new ProjectStore(Path.Combine(_root, "projects.json"));
        var preferences = new FilePreferenceStore(Path.Combine(_root, "preferences.json"));
        var actions = new FileActionService(_store, preferences, store);
        var plans = new ProjectPlanService(actions, store, Path.Combine(_root, "planes"));
        var project = store.Create("Cálculo 2026", ProjectKind.Universidad, Path.Combine(_root, "destino"));
        return (store, preferences, actions, plans, project);
    }

    private static void Tag(ProjectStore store, ProjectDefinition project, params FileItem[] files)
    {
        store.Assign(files.Select(f => f.FullPath), project.Id);
        ProjectStore.Apply(files, store.Load());
    }

    [Fact]
    public void CreatingProjectOnlyWritesMetadataAndRejectsDuplicates()
    {
        var context = ProjectContext();
        Assert.False(Directory.Exists(context.Project.DestinationRoot));
        Assert.Single(context.Store.Load().Projects);
        Assert.Throws<InvalidOperationException>(() => context.Store.Create("CÁLCULO 2026", ProjectKind.Universidad, context.Project.DestinationRoot));
    }

    [Fact]
    public void AssignmentsPersistWithoutMovingAndSuppressGenericOrganization()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/setup.exe");
        new ClassificationService().Classify([file]);
        Tag(context.Store, context.Project, file);
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.False(file.IsSafeSuggestion);
        Assert.Equal(0, new DocumentOrganizerService().PrepareFolderOrganization([file], _root));
        Assert.Equal(0, new DocumentOrganizerService().PrepareDocumentsForOrganization([file], _root));
        Assert.Equal(ReviewPriority.ProbablyImportant, file.ReviewPriority);
        Assert.Equal(context.Project.Id, context.Store.Load().Assignments[file.FullPath.ToUpperInvariant()]);
        Assert.True(File.Exists(file.FullPath));
        Assert.False(Directory.Exists(context.Project.DestinationRoot));
    }

    [Fact]
    public void PlanIsPersistedWithExactPathsWithoutChangingFilesOrModels()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var entry = Assert.Single(plan.Moves);
        Assert.Equal(Path.Combine(context.Project.DestinationRoot, file.Name), entry.DestinationPath);
        Assert.True(File.Exists(plan.RecordPath));
        Assert.False(Directory.Exists(context.Project.DestinationRoot));
        Assert.True(File.Exists(file.FullPath));
        file.Reason = "cambio del modelo de interfaz";
        Assert.NotEqual(file.Reason, entry.File.Reason);
        Assert.Equal(ProjectPlanState.Ready, plan.State);
    }

    [Theory]
    [InlineData("video.prproj")]
    [InlineData("escena.blend")]
    [InlineData("datos.sqlite")]
    public void KnownDependentFilesAreLabelsOnly(string name)
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/" + name);
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        Assert.Empty(plan.Moves);
        Assert.Single(plan.Skipped);
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public async Task RecursiveInventoryFilesCanBePlannedForProjectMoves()
    {
        var context = ProjectContext();
        CreateFile("entrada/subcarpeta/apuntes.pdf");
        var scan = await new FileScanService().ScanAsync(Path.Combine(_root, "entrada"), scanOptions: new ScanOptions { IncludeSubfolders = true });
        var file = Assert.Single(scan.Files);
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        Assert.Equal(file.FullPath, Assert.Single(plan.Moves).File.FullPath);
        Assert.Empty(plan.Skipped);
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ProtectedFilesRemainProtectedAfterLabelling()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/clave.key");
        new ProtectionService().Apply([file], new AppSettings { ProtectRecentDays = 0 });
        Tag(context.Store, context.Project, file);
        Assert.True(file.IsProtected);
        Assert.Equal(ReviewPriority.Keep, file.ReviewPriority);
        Assert.Empty(context.Plans.Build(context.Project, [file]).Moves);
    }

    [Fact]
    public void DuplicateNamesAndExistingTargetsAreOmittedRatherThanRenamedOrOverwritten()
    {
        var context = ProjectContext();
        var a = CreateFile("entradaA/apuntes.pdf");
        var b = CreateFile("entradaB/apuntes.pdf");
        var c = CreateFile("entradaC/foto.jpg");
        CreateFile("destino/foto.jpg", "no sobrescribir");
        Tag(context.Store, context.Project, a, b, c);
        var plan = context.Plans.Build(context.Project, [a, b, c]);
        Assert.Single(plan.Moves);
        Assert.Equal(2, plan.Skipped.Count);
        Assert.Equal("no sobrescribir", File.ReadAllText(Path.Combine(_root, "destino", "foto.jpg")));
    }

    [Fact]
    public void ExecutionKeepsNamesLabelsAndKeepDecisionAndSupportsUndo()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        Tag(context.Store, context.Project, file);
        context.Preferences.Set(file.FullPath, FileDecision.Keep);
        var plan = context.Plans.Build(context.Project, [file]);
        context.Plans.Execute(plan);
        var target = Assert.Single(plan.Moves).DestinationPath;
        Assert.False(File.Exists(file.FullPath));
        Assert.Equal("contenido de prueba", File.ReadAllText(target));
        Assert.Equal(context.Project.Id, context.Store.Load().Assignments[target]);
        Assert.Equal(FileDecision.Keep, context.Preferences.Load()[target]);
        Assert.Equal(ProjectPlanState.Completed, plan.State);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan));
        context.Actions.UndoLast();
        Assert.True(File.Exists(file.FullPath));
        Assert.Equal(context.Project.Id, context.Store.Load().Assignments[file.FullPath]);
    }

    [Fact]
    public void AllSourcesAreRevalidatedBeforeAnyMove()
    {
        var context = ProjectContext();
        var a = CreateFile("entrada/a.pdf");
        var b = CreateFile("entrada/b.pdf");
        Tag(context.Store, context.Project, a, b);
        var plan = context.Plans.Build(context.Project, [a, b]);
        File.AppendAllText(b.FullPath, " modificado");
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan));
        Assert.Equal(0, plan.MovedCount);
        Assert.Equal(ProjectPlanState.Failed, plan.State);
        Assert.True(File.Exists(a.FullPath));
        Assert.False(Directory.Exists(context.Project.DestinationRoot));
    }

    [Fact]
    public void DestinationCreatedAfterPreviewCannotBeOverwritten()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        CreateFile("destino/apuntes.pdf", "nuevo archivo");
        Assert.Throws<IOException>(() => context.Plans.Execute(plan));
        Assert.Equal("nuevo archivo", File.ReadAllText(plan.Moves[0].DestinationPath));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void DecisionsAndMembershipAreReloadedAfterPreview()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        context.Store.Assign([file.FullPath], null);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan));
        Tag(context.Store, context.Project, file);
        var another = context.Plans.Build(context.Project, [file]);
        context.Preferences.Set(file.FullPath, FileDecision.Protect);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(another));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void AlteredPlanCannotEscapeItsProjectDestination()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        Tag(context.Store, context.Project, file);
        var plan = new ProjectMovePlan
        {
            Project = context.Project,
            Moves = [new ProjectMoveEntry { File = file, DestinationPath = Path.Combine(_root, "fuera", file.Name) }]
        };
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan));
        Assert.Equal(0, plan.MovedCount);
        Assert.True(File.Exists(file.FullPath));
        Assert.False(Directory.Exists(Path.Combine(_root, "fuera")));
    }

    [Fact]
    public void DestinationAssignedToAnotherProjectIsCaughtBeforeAnyMove()
    {
        var context = ProjectContext();
        var a = CreateFile("entrada/a.pdf");
        var b = CreateFile("entrada/b.pdf");
        Tag(context.Store, context.Project, a, b);
        var plan = context.Plans.Build(context.Project, [a, b]);
        var other = context.Store.Create("Otro", ProjectKind.Personal, Path.Combine(_root, "otro-destino"));
        context.Store.Assign([plan.Moves[1].DestinationPath], other.Id);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan));
        Assert.Equal(0, plan.MovedCount);
        Assert.True(File.Exists(a.FullPath));
        Assert.True(File.Exists(b.FullPath));
    }

    [Fact]
    public void CancellationBeforeExecutionDoesNotMoveFiles()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => context.Plans.Execute(plan, cts.Token));
        Assert.Equal(ProjectPlanState.Cancelled, plan.State);
        Assert.True(File.Exists(file.FullPath));
    }

    private sealed class ProjectProgress(Action<string> action) : IProgress<string>
    { public void Report(string value) => action(value); }

    [Fact]
    public void MidBatchCancellationRecordsPartialChangesAndLeavesUndoAvailable()
    {
        var context = ProjectContext();
        var a = CreateFile("entrada/a.pdf");
        var b = CreateFile("entrada/b.pdf");
        Tag(context.Store, context.Project, a, b);
        var plan = context.Plans.Build(context.Project, [a, b]);
        using var cts = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => context.Plans.Execute(plan, cts.Token, new ProjectProgress(_ => cts.Cancel())));
        Assert.Equal(ProjectPlanState.Partial, plan.State);
        Assert.Equal(1, plan.MovedCount);
        Assert.True(File.Exists(b.FullPath));
        var persisted = JsonSerializer.Deserialize<ProjectMovePlan>(File.ReadAllText(plan.RecordPath!));
        Assert.NotNull(persisted);
        Assert.Equal(1, persisted.MovedCount);
        Assert.Equal(ProjectPlanState.Partial, persisted.State);
        context.Actions.UndoLast();
        Assert.True(File.Exists(a.FullPath));
    }

    [Fact]
    public void CorruptCatalogIsNotOverwrittenAndBlocksMoves()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        var path = Path.Combine(_root, "projects.json");
        File.WriteAllText(path, "{invalid");
        Assert.Throws<InvalidOperationException>(() => context.Store.Assign([file.FullPath], context.Project.Id));
        Assert.Throws<InvalidOperationException>(() => context.Actions.MoveFile(file.FullPath, Path.Combine(_root, "destino")));
        Assert.Equal("{invalid", File.ReadAllText(path));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public async Task ProjectsUiLabelsUnlabelsAndPreservesDecisionsAcrossScan()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/apuntes.pdf");
        _store.Save(new AppSettings { ProtectRecentDays = 0, DetectInstalledSoftware = false, DetectCrossFolderDuplicates = false, EnableOcrHints = false });
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, context.Preferences, context.Store);
        var history = new HistoryStore(Path.Combine(_root, "history.json"));
        var impact = new ImpactPreviewService();
        var organizer = new DocumentOrganizerService();
        var actions = new ActionViewModel(context.Actions, impact, organizer, history);
        var main = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan,
            actions, impact, organizer, history, context.Actions, context.Preferences, context.Store);
        try
        {
            scan.SelectFolder(Path.GetDirectoryName(file.FullPath)!);
            await scan.ScanAsync();
            var item = Assert.Single(main.Files);
            main.AssignProjectCommand.Execute(item);
            Assert.Equal(context.Project.Id, item.Model.ProjectId);
            Assert.False(item.CanApply);
            Assert.Contains(item, main.ProjectsVM.ProjectFiles);
            main.SelectedProjectFilter = Assert.Single(main.ProjectFilters, f => f.ProjectId == context.Project.Id);
            Assert.Single(main.Files);
            main.SelectedProjectFilter = Assert.Single(main.ProjectFilters, f => f.OnlyUnassigned);
            Assert.Empty(main.Files);
            main.SelectedProjectFilter = Assert.Single(main.ProjectFilters, f => f.ProjectId == context.Project.Id);
            main.SearchText = "Cálculo";
            Assert.Single(main.Files);
            main.KeepFileCommand.Execute(item);
            Assert.Equal(SuggestedAction.Review, item.Model.SuggestedAction);
            main.ProjectsVM.UnassignFileCommand.Execute(item);
            Assert.Null(item.Model.ProjectId);
            Assert.Equal(FileDecision.Keep, item.Model.UserDecision);
            Assert.True(File.Exists(file.FullPath));
            Assert.Empty(main.ProjectsVM.ProjectFiles);
            Assert.Empty(main.Files);
            main.ProjectsVM.NewProjectName = "Proyecto nuevo";
            main.ProjectsVM.NewProjectKind = ProjectKind.Personal;
            main.ProjectsVM.DestinationRoot = Path.Combine(_root, "nuevo-destino");
            main.ProjectsVM.CreateProjectCommand.Execute(null);
            Assert.Contains(main.ProjectFilters, f => f.Label.Contains("Proyecto nuevo"));
        }
        finally { CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default.UnregisterAll(main); }
    }
}
