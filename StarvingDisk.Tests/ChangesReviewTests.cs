using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public async Task ChangesViewCombinesFiltersAndNeverChangesExistingCleanupSelections()
    {
        var preferences = PreferenceStore(); var projects = new ProjectStore(Path.Combine(_root, "projects.json"));
        var actions = new FileActionService(_store, preferences, projects); var impact = new ImpactPreviewService();
        var history = new HistoryStore(Path.Combine(_root, "history.json")); var organizer = new DocumentOrganizerService();
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root);
        var vm = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan,
            new ActionViewModel(actions, impact, organizer, history), impact, organizer, history, actions, preferences, projects,
            new ProjectPlanService(actions, projects, Path.Combine(_root, "plans")));
        var unchanged = CreateFile("unchanged.pdf"); unchanged.SuggestedAction = SuggestedAction.MoveToDocuments; unchanged.IsSafeSuggestion = true;
        var missing = CreateFile("missing.pdf");
        var modified = CreateFile("modified.pdf", "old");
        var at = DateTime.UtcNow.AddMinutes(-1);
        ScanResult Result(List<FileItem> files, DateTime time) => new() { FolderPath = _root, Files = files, RootIdentity = new(1, 5, 0), CompletedUtc = time };
        try
        {
            var first = Result([unchanged, missing, modified], at); scan.LastResult = first;
            vm.Receive(new ScanCompletedMessage(first.Files.ToList(), first)); await vm.ChangesVM.PendingLoad;
            vm.OpenReviewViewCommand.Execute("Changes");
            Assert.Empty(vm.Files); Assert.Contains("comparación", vm.EmptyListTitle);
            File.WriteAllText(modified.FullPath, "modified content longer than before");
            var changed = Snapshot(modified.FullPath); var added = CreateFile("new.pdf");
            var second = Result([unchanged, changed, added], at.AddSeconds(1)); scan.LastResult = second;
            vm.Receive(new ScanCompletedMessage(second.Files.ToList(), second)); await vm.ChangesVM.PendingLoad;
            Assert.Equal(ReviewView.Changes, vm.ReviewView);
            Assert.Equal(2, vm.MatchingFilesCount); Assert.Equal(2, vm.Files.Count);
            Assert.DoesNotContain(vm.Files, row => row.FullPath == unchanged.FullPath || row.FullPath == missing.FullPath);
            Assert.Equal(1, vm.SelectedCount); Assert.True(vm.HasHiddenSelection);
            Assert.All(vm.Files, row => Assert.False(row.IsSelected));
            vm.SearchText = "new"; Assert.Equal(added.FullPath, Assert.Single(vm.Files).FullPath);
            vm.SearchText = "absent"; Assert.Empty(vm.Files); Assert.Contains("con estos filtros", vm.EmptyListTitle);
            vm.ChangesVM.ReviewChangesCommand.Execute(null);
            Assert.Equal("", vm.SearchText); Assert.Equal(2, vm.Files.Count); Assert.Equal(1, vm.SelectedCount);
            vm.ClearListFiltersCommand.Execute(null);
            Assert.Equal(ReviewView.All, vm.ReviewView); Assert.Equal(3, vm.Files.Count); Assert.Equal(1, vm.SelectedCount);
            Assert.True(File.Exists(missing.FullPath)); // Absence is an inventory observation, not a deletion command.
            Assert.Equal(0, actions.UndoCount);
            vm.ChangesVM.Reset(); vm.OpenReviewViewCommand.Execute("Changes"); Assert.Empty(vm.Files);
        }
        finally { vm.ChangesVM.Dispose(); vm.MapVM.Dispose(); CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default.UnregisterAll(vm); }
    }
}

public sealed class ChangesReviewIndexTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "StarvingDisk-ChangeFilterTests", Guid.NewGuid().ToString("N"));
    private static FileItem File(string name) => new() { FullPath = @"C:\Inventory\" + name, Name = name, Extension = ".txt", SizeBytes = 10, ModifiedUtc = DateTime.UnixEpoch };
    private static ScanResult Result(FileItem[] files, DateTime time, bool partial = false) => new()
    { FolderPath = @"C:\Inventory", Files = files, RootIdentity = new(1, 5, 0), CompletedUtc = time, StopReason = partial ? "límite" : null };
    [Fact]
    public async Task EveryPresentChangeIsIndexedEvenWhenTheSummarySamplesOnlyTwoHundred()
    {
        var store = new ScanBaselineStore(_directory); var at = DateTime.UtcNow.AddMinutes(-1);
        await store.ObserveAsync(Result([File("gone.txt")], at));
        var files = Enumerable.Range(0, 250).Select(i => File("new" + i + ".txt")).ToArray();
        using var vm = new ScanChangesViewModel(store); vm.Observe(Result(files, at.AddSeconds(1))); await vm.PendingLoad;
        Assert.Equal(200, vm.Report.Changes.Count); Assert.Equal(250, vm.Report.CurrentChangedPaths.Count);
        Assert.Equal(250, files.Count(vm.HasCurrentChange));
        Assert.False(vm.HasCurrentChange(File(files[0].Name))); // Same path from another snapshot is not current evidence.
        var requests = 0; vm.ReviewRequested += _ => requests++;
        vm.NavigationEnabled = false; vm.ReviewChangesCommand.Execute(null); Assert.Equal(0, requests);
        vm.NavigationEnabled = true; vm.ReviewChangesCommand.Execute(null); Assert.Equal(1, requests);
        vm.Observe(Result([], at.AddSeconds(2), partial: true)); await vm.PendingLoad;
        Assert.All(files, file => Assert.False(vm.HasCurrentChange(file)));
        Assert.False(vm.ReviewChangesCommand.CanExecute(null));
    }
    [Fact]
    public async Task MissingOnlyComparisonDoesNotExposeAReviewActionForAbsentFiles()
    {
        var store = new ScanBaselineStore(_directory); var at = DateTime.UtcNow.AddMinutes(-1);
        await store.ObserveAsync(Result([File("gone.txt")], at));
        using var vm = new ScanChangesViewModel(store); vm.Observe(Result([], at.AddSeconds(1))); await vm.PendingLoad;
        Assert.True(vm.Report.Compared); Assert.Equal(1, vm.Report.NotSeen);
        Assert.Empty(vm.Report.CurrentChangedPaths); Assert.False(vm.ReviewChangesCommand.CanExecute(null));
    }
    [Fact]
    public void ChangesOrderingFailsClosedWithoutCurrentEvidence()
    {
        var file = File("new.txt");
        Assert.False(FileListOrdering.MatchesView(file, ReviewView.Changes));
        Assert.True(FileListOrdering.MatchesView(file, ReviewView.Changes, hasObservedChange: true));
        Assert.True(FileListOrdering.MatchesView(file, ReviewView.All));
    }
    public void Dispose()
    {
        var expected = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StarvingDisk-ChangeFilterTests"));
        if (Path.GetDirectoryName(Path.GetFullPath(_directory)) != expected || !Guid.TryParseExact(Path.GetFileName(_directory), "N", out _)) throw new IOException("Fixture fuera de su raíz.");
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
