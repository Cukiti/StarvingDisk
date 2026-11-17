using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private (ActionViewModel View, FileActionService Actions, HistoryStore History) BatchContext(string historyName = "batch-history.json")
    {
        var actions = new FileActionService(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "batch-projects.json")));
        var history = new HistoryStore(Path.Combine(_root, historyName));
        return (new(actions, new ImpactPreviewService(), new DocumentOrganizerService(), history), actions, history);
    }
    private FileItemViewModel BatchFile(string name)
    {
        var file = CreateFile(name);
        file.SuggestedAction = SuggestedAction.MoveToCustom;
        file.CustomDestination = Path.Combine(_root, "organized");
        return new(file);
    }

    [Fact]
    public async Task ReviewedMoveUsesExactLiteralDestinationAndRejectsLateConflicts()
    {
        var context = BatchContext();
        var first = BatchFile("first.pdf");
        var second = BatchFile("second.pdf");
        var folder = Directory.CreateDirectory(Path.Combine(_root, "{Documents}")).FullName;
        var firstTarget = Path.Combine(folder, first.Name);
        var secondTarget = Path.Combine(folder, second.Name);
        File.WriteAllText(secondTarget, "ocupado");
        await context.View.RunReviewedMoveAsync([first, second], folder, [(first, first.Model), (second, second.Model)],
            new Dictionary<string, string> { [first.FullPath] = firstTarget, [second.FullPath] = secondTarget });
        Assert.Equal(1, context.View.LastReport?.Moved);
        Assert.Equal(1, context.View.LastReport?.Failed);
        Assert.Equal("contenido de prueba", File.ReadAllText(firstTarget));
        Assert.True(File.Exists(second.FullPath));
        Assert.Equal("ocupado", File.ReadAllText(secondTarget));
        Assert.Equal(first.FullPath, context.Actions.UndoLast()?.OriginalPath);
        Assert.True(File.Exists(first.FullPath));
    }

    [Fact]
    public async Task ReadableFileLockedAgainstDeletionReportsWindowsCauseAndCanBeRetried()
    {
        var context = BatchContext();
        var locked = BatchFile("en-uso.pdf");
        var available = BatchFile("disponible.pdf");
        var destination = locked.Model.CustomDestination!;
        using (var handle = File.Open(locked.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Equal("contenido de prueba", File.ReadAllText(locked.FullPath));
            await context.View.RunCustomActionAsync([locked, available], "organized");
            var report = context.View.LastReport!;
            Assert.Equal(1, report.Completed);
            Assert.Equal(0, report.Pending);
            var failure = Assert.Single(report.Failures);
            Assert.Equal(locked.FullPath, failure.FullPath);
            Assert.Contains("El archivo está en uso", failure.Reason);
            Assert.Contains("Windows 32", failure.Reason);
            var record = Assert.Single(context.Actions.Journal.List().Records, entry => entry.SourcePath == locked.FullPath);
            Assert.Equal(OperationJournalState.Failed, record.State);
            Assert.Equal(failure.Reason, record.Error);
            Assert.True(File.Exists(locked.FullPath));
            Assert.False(File.Exists(Path.Combine(destination, locked.Name)));
            Assert.True(File.Exists(Path.Combine(destination, available.Name)));
        }

        await context.View.RunCustomActionAsync([locked], "organized");
        Assert.Equal(1, context.View.LastReport!.Completed);
        Assert.Empty(context.View.LastReport.Failures);
        Assert.Equal(locked.FullPath, context.Actions.UndoLast()?.OriginalPath);
        Assert.Equal("contenido de prueba", File.ReadAllText(locked.FullPath));
    }

    [Fact]
    public async Task ReadableDestinationWithoutWritePermissionReportsAccessDenied()
    {
        var context = BatchContext();
        var file = BatchFile("documento.pdf");
        var destination = Directory.CreateDirectory(file.Model.CustomDestination!);
        var originalAcl = destination.GetAccessControl(AccessControlSections.Access);
        var restrictedAcl = destination.GetAccessControl(AccessControlSections.Access);
        using var identity = WindowsIdentity.GetCurrent();
        restrictedAcl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.CreateFiles, AccessControlType.Deny));
        try
        {
            destination.SetAccessControl(restrictedAcl);
            Assert.Empty(destination.GetFiles());
            await context.View.RunCustomActionAsync([file], destination.Name);
            var report = context.View.LastReport!;
            Assert.Equal(0, report.Completed);
            var failure = Assert.Single(report.Failures);
            Assert.Equal(file.FullPath, failure.FullPath);
            Assert.Contains("Windows denegó el acceso", failure.Reason);
            Assert.Contains("Windows 5", failure.Reason);
            Assert.True(File.Exists(file.FullPath));
            Assert.Empty(destination.GetFiles());
            Assert.Equal(0, context.Actions.UndoCount);
        }
        finally { destination.SetAccessControl(originalAcl); }
    }

    [Fact]
    public async Task WorkspaceBusyBlocksCustomBatchesBeforeAnyFileIsChanged()
    {
        var context = BatchContext(); var file = BatchFile("first.pdf");
        context.View.SetWorkspaceBusy(true);
        Assert.False(context.View.EmptyTrashCommand.CanExecute(null));
        await context.View.RunCustomActionAsync([file], "organized");
        Assert.True(File.Exists(file.FullPath)); Assert.Null(context.View.LastReport); Assert.Equal(0, context.Actions.UndoCount);
        context.View.SetWorkspaceBusy(false);
        await context.View.RunCustomActionAsync([file], "organized");
        Assert.Equal(1, context.View.LastReport!.Completed);
    }

    [Fact]
    public async Task CancellationAlsoReleasesTheMainWindowBusyState()
    {
        var context = BatchContext(); var preferences = PreferenceStore();
        var projects = new ProjectStore(Path.Combine(_root, "batch-projects.json"));
        var impact = new ImpactPreviewService(); var organizer = new DocumentOrganizerService();
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root);
        var main = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan,
            context.View, impact, organizer, context.History, context.Actions, preferences, projects,
            new ProjectPlanService(context.Actions, projects, Path.Combine(_root, "plans")));
        var listener = new object();
        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(listener, (_, _) =>
        {
            Assert.True(scan.IsBusy);
            Assert.False(main.SelectNoneCommand.CanExecute(null));
            main.CancelScanCommand.Execute(null);
            Assert.True(context.View.CancellationRequested);
            Assert.False(main.CancelScanCommand.CanExecute(null));
        });
        try
        {
            await context.View.RunCustomActionAsync([BatchFile("first.pdf")], "organized");
            Assert.False(scan.IsBusy); Assert.False(context.View.IsExecuting);
            Assert.Contains("Cancelado", main.StatusText);
            Assert.True(main.SelectNoneCommand.CanExecute(null));
        }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); WeakReferenceMessenger.Default.UnregisterAll(main); }
    }

    [Fact]
    public async Task ImmediateCancellationAlwaysPublishesCompletionAndReleasesBusyState()
    {
        var context = BatchContext(); var file = BatchFile("first.pdf"); var listener = new object();
        ActionCompletedMessage? completed = null;
        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(listener, (_, _) => context.View.CancelActions());
        WeakReferenceMessenger.Default.Register<ActionCompletedMessage>(listener, (_, m) => completed = m);
        try
        {
            await context.View.RunCustomActionAsync([file], "organized");
            Assert.False(context.View.IsExecuting); Assert.False(context.View.CancellationRequested);
            Assert.NotNull(completed); Assert.True(completed.Cancelled);
            Assert.Equal(0, completed.SuccessCount); Assert.Empty(completed.ProcessedItems);
            Assert.Equal(1, context.View.LastReport!.Pending); Assert.Equal(0, context.Actions.UndoCount);
            Assert.True(File.Exists(file.FullPath));
        }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        await context.View.RunCustomActionAsync([file], "organized");
        Assert.Equal(1, context.View.LastReport!.Completed);
    }

    [Fact]
    public async Task MidBatchCancellationReportsOnlyCompletedChangesAndLeavesUndoAvailable()
    {
        var context = BatchContext(); var files = new[] { BatchFile("first.pdf"), BatchFile("second.pdf"), BatchFile("third.pdf") };
        var listener = new object();
        WeakReferenceMessenger.Default.Register<ActionProgressMessage>(listener, (_, _) => context.View.CancelActions());
        try { await context.View.RunCustomActionAsync(files.ToList(), "organized"); }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        var report = context.View.LastReport!;
        Assert.True(report.Cancelled); Assert.Equal(1, report.Completed); Assert.Equal(2, report.Pending); Assert.Equal(0, report.Failed);
        Assert.False(File.Exists(files[0].FullPath)); Assert.True(File.Exists(files[1].FullPath));
        Assert.Equal(1, context.Actions.UndoCount); Assert.True(context.History.Load()[0].WasCancelled);
        Assert.Equal(_root, context.History.Load()[0].FolderPath);
        context.Actions.UndoLast(); Assert.True(File.Exists(files[0].FullPath));
    }

    [Fact]
    public async Task ASecondBatchDoesNotCancelOrOverlapTheRunningOne()
    {
        var context = BatchContext(); var first = BatchFile("first.pdf"); var second = BatchFile("second.pdf");
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim(); var listener = new object();
        WeakReferenceMessenger.Default.Register<ActionProgressMessage>(listener, (_, _) => { reached.TrySetResult(); resume.Wait(TimeSpan.FromSeconds(5)); });
        try
        {
            var running = context.View.RunCustomActionAsync([first, second], "organized");
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(context.View.IsExecuting); Assert.False(context.View.UndoCommand.CanExecute(null));
            await context.View.RunCustomActionAsync([second], "another");
            Assert.False(context.View.CancellationRequested); Assert.True(File.Exists(second.FullPath));
            resume.Set(); await running;
            Assert.Equal(2, context.View.LastReport!.Completed); Assert.False(context.View.LastReport.Cancelled);
            Assert.Equal(2, context.Actions.UndoCount);
        }
        finally { resume.Set(); WeakReferenceMessenger.Default.UnregisterAll(listener); }
    }

    [Fact]
    public async Task ConfirmedModelsAreCopiedAndFailuresDoNotRemoveUnchangedFiles()
    {
        var context = BatchContext(); var first = BatchFile("first.pdf"); var changed = BatchFile("changed.pdf");
        File.AppendAllText(changed.FullPath, "changed since scan");
        var listener = new object(); ActionCompletedMessage? completed = null;
        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(listener, (_, _) => first.Model.SuggestedAction = SuggestedAction.Review);
        WeakReferenceMessenger.Default.Register<ActionCompletedMessage>(listener, (_, m) => completed = m);
        try { await context.View.RunCustomActionAsync([first, changed], "organized"); }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        Assert.Equal(1, context.View.LastReport!.Moved); Assert.Equal(1, context.View.LastReport.Failed);
        Assert.Equal(changed.FullPath, Assert.Single(context.View.LastReport.Failures).FullPath);
        Assert.Same(first, Assert.Single(completed!.ProcessedItems));
        Assert.True(File.Exists(changed.FullPath)); Assert.False(context.View.IsExecuting);
    }

    [Fact]
    public async Task HistoryWriteFailureDoesNotHideAppliedChangesOrLoseUndo()
    {
        var context = BatchContext("blocked-history"); Directory.CreateDirectory(Path.Combine(_root, "blocked-history"));
        var file = BatchFile("first.pdf");
        await context.View.RunCustomActionAsync([file], "organized");
        Assert.Equal(1, context.View.LastReport!.Completed);
        Assert.Contains("historial", context.View.LastReport.Warning);
        Assert.Equal(1, context.Actions.UndoCount); Assert.False(context.View.IsExecuting);
    }

    [Fact]
    public void UndoRefusesAFileEditedAfterTheMoveAndKeepsItsEntry()
    {
        var context = BatchContext(); var file = BatchFile("first.pdf");
        var moved = context.Actions.ApplySuggestion(file.Model);
        File.AppendAllText(moved.ResultPath, "user edits after organization");
        Assert.Throws<InvalidOperationException>(() => context.Actions.UndoLast());
        Assert.Equal(1, context.Actions.UndoCount); Assert.True(File.Exists(moved.ResultPath)); Assert.False(File.Exists(file.FullPath));
    }

    [Fact]
    public void SuccessfulUndoRunsExclusivelyAndRequestsAFreshInventory()
    {
        var context = BatchContext(); var file = BatchFile("first.pdf");
        context.Actions.ApplySuggestion(file.Model); context.View.RefreshUndoState();
        Assert.Contains(file.FullPath, context.View.UndoToolTip);
        var listener = new object(); var refreshes = 0;
        WeakReferenceMessenger.Default.Register<InventoryRefreshRequestedMessage>(listener, (_, _) => refreshes++);
        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(listener, (_, _) =>
        {
            Assert.True(context.View.IsExecuting);
            Assert.False(context.View.CanCancelOperation);
            Assert.False(context.View.UndoCommand.CanExecute(null));
        });
        try { context.View.UndoCommand.Execute(null); }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        Assert.True(File.Exists(file.FullPath)); Assert.False(context.View.IsExecuting);
        Assert.Equal(1, refreshes); Assert.Equal(0, context.Actions.UndoCount);
        Assert.Equal("Deshacer", context.View.LastReport!.Operation);
    }
}

public sealed class RecycleBinIdentityTests
{
    [Theory]
    [InlineData(@"C:\Users\Student\Documents", "report.pdf", true)]
    [InlineData(@"C:\Users\Student\Documents\report.pdf", "report.pdf", true)]
    [InlineData(@"C:\Other", "report.pdf", false)]
    [InlineData(null, "report.pdf", false)]
    [InlineData(@"C:\$Recycle.Bin\user", "report.pdf", false)]
    [InlineData("31/10/2026", "report.pdf", false)]
    [InlineData(@"C:\Users\Student\Documents", "other.pdf", false)]
    public void NameAloneOrUnknownOriginalLocationNeverAuthorizesRestore(string? location, string name, bool matches)
        => Assert.Equal(matches, RecycleBinIdentity.Matches(@"C:\Users\Student\Documents\report.pdf", name, location));

    [Fact]
    public void AmbiguousAndMissingMatchesRequireManualReview()
    {
        Assert.Throws<IOException>(() => RecycleBinIdentity.EnsureUniqueMatch(0));
        Assert.Throws<IOException>(() => RecycleBinIdentity.EnsureUniqueMatch(2));
        RecycleBinIdentity.EnsureUniqueMatch(1);
    }
}
