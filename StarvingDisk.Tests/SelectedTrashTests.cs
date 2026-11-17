using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private sealed class ManualSelection : IDisposable
    {
        public ManualSelection(List<FileItemViewModel> files) =>
            WeakReferenceMessenger.Default.Register<RequestFilesMessage>(this, (_, message) => message.Reply(files));
        public void Dispose() => WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    private (ActionViewModel View, FileActionService Actions) ManualTrashContext(Func<ImpactPreview, bool> confirm)
    {
        var actions = new FileActionService(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "manual-projects.json")));
        return (new(actions, new ImpactPreviewService(), new DocumentOrganizerService(),
            new HistoryStore(Path.Combine(_root, "manual-history.json")), confirmSelectedTrash: confirm), actions);
    }

    [Fact]
    public async Task ManualTrashReviewsExactSelectedPathsAndCancelPreservesProposalsAndFiles()
    {
        var first = BatchFile("selected.pdf"); first.IsSelected = true;
        var second = BatchFile("unselected.pdf"); second.IsSelected = false;
        using var selection = new ManualSelection([first, second]);
        var context = ManualTrashContext(preview =>
        {
            Assert.Equal(1, preview.TrashCount); Assert.Equal(0, preview.MoveCount);
            var item = Assert.Single(preview.Items);
            Assert.Equal(first.FullPath, item.SourcePath); Assert.Equal("Papelera de Windows", item.DestinationFolder);
            Assert.Equal(first.SizeBytes, preview.BytesToTrash);
            Assert.True(File.Exists(first.FullPath)); Assert.Equal(SuggestedAction.MoveToCustom, first.SuggestedAction);
            return false;
        });
        Assert.True(context.View.TrashSelectedCommand.CanExecute(null));
        await context.View.TrashSelectedCommand.ExecuteAsync(null);
        Assert.Null(context.View.LastReport); Assert.Equal(0, context.Actions.UndoCount);
        Assert.True(File.Exists(first.FullPath)); Assert.True(File.Exists(second.FullPath));
        Assert.True(first.IsSelected); Assert.Equal(SuggestedAction.MoveToCustom, first.SuggestedAction);
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("protect")]
    [InlineData("later")]
    [InlineData("protected")]
    [InlineData("inventory")]
    [InlineData("external")]
    public async Task ManualTrashRejectsEntireMixedSelectionWithoutSilentlySkippingBlockedFiles(string block)
    {
        var allowed = new FileItemViewModel(CreateFile("allowed.pdf")) { IsSelected = true };
        var source = CreateFile("blocked.pdf");
        var blocked = block switch
        {
            "inventory" => new FileItem { FullPath = source.FullPath, Name = source.Name, Extension = source.Extension, IsInventoryOnly = true },
            "external" => new FileItem { FullPath = source.FullPath, Name = source.Name, Extension = source.Extension, IsExternalComparisonReference = true },
            _ => source
        };
        if (block == "keep") blocked.UserDecision = FileDecision.Keep;
        if (block == "protect") blocked.UserDecision = FileDecision.Protect;
        if (block == "later") blocked.UserDecision = FileDecision.ReviewLater;
        if (block == "protected") blocked.IsProtected = true;
        var blockedView = new FileItemViewModel(blocked) { IsSelected = true };
        using var selection = new ManualSelection([allowed, blockedView]);
        var context = ManualTrashContext(_ => throw new InvalidOperationException("No debe abrirse la confirmación."));
        Assert.False(context.View.TrashSelectedCommand.CanExecute(null));
        await context.View.TrashSelectedCommand.ExecuteAsync(null); // Also guard direct invocation.
        Assert.Null(context.View.LastReport); Assert.Equal(0, context.Actions.UndoCount);
        Assert.True(File.Exists(allowed.FullPath)); Assert.True(File.Exists(source.FullPath));
    }

    [Fact]
    public async Task ManualTrashRequiresSelectionAndAnIdleWorkspace()
    {
        var file = new FileItemViewModel(CreateFile("review.pdf"));
        using var selection = new ManualSelection([file]);
        var context = ManualTrashContext(_ => throw new InvalidOperationException("No debe abrirse la confirmación."));
        Assert.False(context.View.TrashSelectedCommand.CanExecute(null));
        await context.View.TrashSelectedCommand.ExecuteAsync(null);
        file.IsSelected = true;
        context.View.SetWorkspaceBusy(true);
        Assert.False(context.View.TrashSelectedCommand.CanExecute(null));
        await context.View.TrashSelectedCommand.ExecuteAsync(null);
        Assert.Null(context.View.LastReport); Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public async Task ManualTrashCanSendAReviewOnlyFileAndRestoreItUsingTheRecordedReceipt()
    {
        var file = new FileItemViewModel(CreateFile("manually-reviewed.pdf")) { IsSelected = true };
        var untouched = CreateFile("untouched.pdf");
        using var selection = new ManualSelection([file, new(untouched)]);
        var context = ManualTrashContext(_ => true);
        var listener = new object(); ActionCompletedMessage? completed = null;
        WeakReferenceMessenger.Default.Register<ActionCompletedMessage>(listener, (_, message) => completed = message);
        try
        {
            await context.View.TrashSelectedCommand.ExecuteAsync(null);
            Assert.Equal(1, context.View.LastReport!.Trashed); Assert.Equal(0, context.View.LastReport.Moved);
            Assert.Equal(0, context.View.LastReport.Failed); Assert.False(File.Exists(file.FullPath));
            Assert.Same(file, Assert.Single(completed!.ProcessedItems));
            Assert.Equal(SuggestedAction.Review, file.SuggestedAction); Assert.True(File.Exists(untouched.FullPath));
            Assert.Equal(1, context.Actions.UndoCount);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(listener);
            if (context.Actions.CanUndo) context.Actions.UndoLast();
        }
        Assert.True(File.Exists(file.FullPath)); Assert.Equal("contenido de prueba", File.ReadAllText(file.FullPath));
    }

    [Fact]
    public async Task SingleTrashFromRecursiveScanUsesOnlyClickedFileAndCanUndo()
    {
        var target = CreateFile("Curso/subcarpeta/descartar.txt");
        var other = CreateFile("Otro/conservar.txt");
        var inventory = await Inventory();
        var rows = inventory.Files.Select(file => new FileItemViewModel(file)).ToList();
        var clicked = Assert.Single(rows, row => row.FullPath == target.FullPath);
        var marked = Assert.Single(rows, row => row.FullPath == other.FullPath);
        marked.IsSelected = true;
        using var selection = new ManualSelection(rows);
        var context = ManualTrashContext(preview =>
        {
            Assert.Equal(target.FullPath, Assert.Single(preview.Items).SourcePath);
            return true;
        });
        try
        {
            await context.View.TrashFileCommand.ExecuteAsync(clicked);
            Assert.Equal(1, context.View.LastReport?.Trashed);
            Assert.False(File.Exists(target.FullPath));
            Assert.True(marked.IsSelected);
            Assert.True(File.Exists(other.FullPath));
        }
        finally
        {
            if (context.Actions.CanUndo) context.Actions.UndoLast();
        }
        Assert.Equal("contenido de prueba", File.ReadAllText(target.FullPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecentFileCanBeRecycledOnlyThroughItsExplicitReview(bool confirm)
    {
        var target = CreateFile("reciente.txt");
        File.SetLastWriteTimeUtc(target.FullPath, DateTime.UtcNow);
        _store.Update(settings => settings.ProtectRecentDays = 3);
        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == target.FullPath);
        new ProtectionService().Apply([file], _store.Load());
        var row = new FileItemViewModel(file);
        using var selection = new ManualSelection([row]);
        var context = ManualTrashContext(preview =>
        {
            Assert.Equal(1, preview.ReviewedRecentCount);
            Assert.Equal(file.FullPath, Assert.Single(preview.Items).SourcePath);
            return confirm;
        });
        Assert.True(row.CanSendToRecycleBin);
        Assert.False(row.CanSelect);
        Assert.False(row.IsSelected);
        Assert.Throws<InvalidOperationException>(() => context.Actions.TrashFile(file.FullPath));
        row.IsSelected = true;
        Assert.False(context.View.TrashSelectedCommand.CanExecute(null));
        row.IsSelected = false;
        try
        {
            await context.View.TrashFileCommand.ExecuteAsync(row);
            Assert.Equal(!confirm, File.Exists(file.FullPath));
            if (confirm)
            {
                var receipt = Assert.Single(context.Actions.Journal.List().Records);
                Assert.True(receipt.Result?.ReviewedRecentFile);
                Assert.Equal(receipt.Id, context.Actions.ReviewRecovery(receipt.Id).Id);
            }
        }
        finally { if (context.Actions.CanUndo) context.Actions.UndoLast(); }
        Assert.Equal("contenido de prueba", File.ReadAllText(file.FullPath));
    }

    [Fact]
    public async Task AWhitelistAddedDuringRecentFileReviewBlocksRemoval()
    {
        var target = CreateFile("reciente.txt");
        File.SetLastWriteTimeUtc(target.FullPath, DateTime.UtcNow);
        _store.Update(settings => settings.ProtectRecentDays = 3);
        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == target.FullPath);
        new ProtectionService().Apply([file], _store.Load());
        var row = new FileItemViewModel(file);
        using var selection = new ManualSelection([row]);
        var context = ManualTrashContext(_ =>
        {
            _store.Update(settings => settings.WhitelistPatterns.Add("reciente.txt"));
            return true;
        });
        await context.View.TrashFileCommand.ExecuteAsync(row);
        Assert.Equal(1, context.View.LastReport!.Failed);
        Assert.Contains("Lista blanca", Assert.Single(context.View.LastReport.Failures).Reason);
        Assert.True(File.Exists(file.FullPath));
        Assert.Empty(context.Actions.Journal.List().Records);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UnavailableRecycleRequiresExplicitChoiceAndRecordsPermanentDeletionSeparately(bool confirm, bool multiple)
    {
        var target = CreateFile("revisado.txt");
        var other = CreateFile("no-tocar.txt");
        var second = CreateFile("segundo.txt");
        var rows = (await Inventory()).Files.Select(file => new FileItemViewModel(file)).ToList();
        var clicked = Assert.Single(rows, row => row.FullPath == target.FullPath);
        clicked.IsSelected = multiple;
        Assert.Single(rows, row => row.FullPath == second.FullPath).IsSelected = multiple;
        Assert.Single(rows, row => row.FullPath == other.FullPath).IsSelected = !multiple;
        using var selection = new ManualSelection(rows);
        var history = new HistoryStore(Path.Combine(_root, "delete-history.json"));
        var actions = new FileActionService(_store, PreferenceStore(), checkRecycle: path =>
            new RecycleCapability(Path.GetPathRoot(path)!, false, "Unidad sintética sin Papelera"));
        var view = new ActionViewModel(actions, new ImpactPreviewService(), new DocumentOrganizerService(), history,
            confirmSelectedTrash: _ => throw new InvalidOperationException("La confirmación de Papelera es independiente."))
        {
            ChooseUnavailableTrash = proposed =>
            {
                Assert.Equal(multiple ? 2 : 1, proposed.Count);
                Assert.Contains(clicked, proposed);
                Assert.DoesNotContain(proposed, row => row.FullPath == other.FullPath);
                return confirm ? StarvingDisk.Views.UnavailableRecycleChoice.Delete : StarvingDisk.Views.UnavailableRecycleChoice.Cancel;
            }
        };
        if (multiple) await view.TrashSelectedCommand.ExecuteAsync(null);
        else await view.TrashFileCommand.ExecuteAsync(clicked);
        Assert.True(File.Exists(other.FullPath));
        Assert.Equal(0, actions.UndoCount);
        Assert.Equal(!confirm, File.Exists(target.FullPath));
        if (!confirm)
        {
            Assert.Null(view.LastReport);
            Assert.Empty(actions.Journal.List().Records);
            return;
        }
        var expected = multiple ? 2 : 1;
        Assert.Equal(expected, view.LastReport!.DeletedPermanently);
        Assert.Equal(0, view.LastReport.Trashed);
        Assert.Equal(expected, Assert.Single(history.Load()).DeletedPermanentlyCount);
        Assert.Equal(expected, actions.Journal.List().Records.Count);
        Assert.All(actions.Journal.List().Records, record =>
        {
            Assert.Equal(ActionType.DeletePermanently, record.Type);
            Assert.Equal(OperationJournalState.Completed, record.State);
            Assert.Throws<InvalidOperationException>(() => actions.ReviewRecovery(record.Id));
        });
    }

    [Fact]
    public async Task ManualTrashUsesTheReviewedActionEvenIfTheLiveProposalChanges()
    {
        var file = BatchFile("proposal.pdf"); file.IsSelected = true;
        using var selection = new ManualSelection([file]);
        var context = ManualTrashContext(preview =>
        {
            Assert.Equal("A papelera", Assert.Single(preview.Items).ActionLabel);
            file.Model.SuggestedAction = SuggestedAction.MoveToDocuments;
            return true;
        });
        try
        {
            await context.View.TrashSelectedCommand.ExecuteAsync(null);
            Assert.Equal(1, context.View.LastReport!.Trashed); Assert.Equal(0, context.View.LastReport.Moved);
            Assert.Equal(SuggestedAction.MoveToDocuments, file.SuggestedAction);
            Assert.Equal(ActionType.Trash, context.Actions.LastUndoEntry!.Type);
        }
        finally { if (context.Actions.CanUndo) context.Actions.UndoLast(); }
    }

    [Fact]
    public async Task NativeRecycleReportsLockedFileWithoutRecyclingIt()
    {
        var row = new FileItemViewModel(CreateFile("abierto.pdf"));
        using var selection = new ManualSelection([row]);
        var context = ManualTrashContext(_ => true);
        using (var held = File.Open(row.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await context.View.TrashFileCommand.ExecuteAsync(row);
            var report = context.View.LastReport!;
            Assert.Equal(0, report.Trashed);
            Assert.Contains("El archivo está en uso", Assert.Single(report.Failures).Reason);
            Assert.True(File.Exists(row.FullPath));
            Assert.Equal(0, context.Actions.UndoCount);
        }
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("removed")]
    [InlineData("persisted-keep")]
    public async Task ManualTrashRevalidatesTheReviewedSourceAndSavedDecisionsBeforeRecycling(string change)
    {
        var file = new FileItemViewModel(CreateFile("stale.pdf")) { IsSelected = true };
        using var selection = new ManualSelection([file]);
        var context = ManualTrashContext(_ =>
        {
            if (change == "changed") File.AppendAllText(file.FullPath, "Nuevo contenido de prueba");
            if (change == "removed") File.Delete(file.FullPath); // Only this fixture.
            if (change == "persisted-keep") PreferenceStore().Set(file.FullPath, FileDecision.Keep);
            return true;
        });
        await context.View.TrashSelectedCommand.ExecuteAsync(null);
        Assert.Equal(0, context.View.LastReport!.Trashed); Assert.Equal(1, context.View.LastReport.Failed);
        Assert.Equal(0, context.Actions.UndoCount); Assert.Equal(change != "removed", File.Exists(file.FullPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualTrashRechecksLiveProtectionAndWorkspaceAfterTheDialog(bool workspaceBusy)
    {
        var file = new FileItemViewModel(CreateFile("guard.pdf")) { IsSelected = true };
        using var selection = new ManualSelection([file]);
        ActionViewModel? view = null;
        var context = ManualTrashContext(_ =>
        {
            if (workspaceBusy) view!.SetWorkspaceBusy(true);
            else file.Model.IsProtected = true;
            return true;
        });
        view = context.View;
        await view.TrashSelectedCommand.ExecuteAsync(null);
        Assert.Null(view.LastReport); Assert.Equal(0, context.Actions.UndoCount); Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public async Task ManualTrashSupportsCancellationBeforeAnyNativeChange()
    {
        var file = new FileItemViewModel(CreateFile("cancelled.pdf")) { IsSelected = true };
        using var selection = new ManualSelection([file]);
        var context = ManualTrashContext(_ => true);
        var listener = new object();
        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(listener, (_, _) => context.View.CancelActions());
        try { await context.View.TrashSelectedCommand.ExecuteAsync(null); }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        Assert.True(context.View.LastReport!.Cancelled); Assert.Equal(1, context.View.LastReport.Pending);
        Assert.Equal(0, context.View.LastReport.Trashed); Assert.True(File.Exists(file.FullPath));
        Assert.False(context.View.IsExecuting); Assert.True(context.View.TrashSelectedCommand.CanExecute(null));
    }
}
