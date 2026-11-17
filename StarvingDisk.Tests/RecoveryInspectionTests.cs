using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private OperationJournalRecord PendingMove(FileItem file, string target, bool captureIdentity = true)
    {
        var info = new FileInfo(file.FullPath);
        return JournalActions().Journal.Prepare(ActionType.Move, file.FullPath, target,
            new(info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc,
                captureIdentity ? new FileStorageInfoReader().Read(file.FullPath, info.Length).Identity : null));
    }
    private byte[] RecordBytes(Guid id) => File.ReadAllBytes(Path.Combine(JournalDirectory, id.ToString("N") + ".json"));

    [Fact]
    public void PendingInspectionObservesOriginalWithoutChangingFilesOrJournal()
    {
        var file = CreateFile("pending/original.txt");
        var record = PendingMove(file, Path.Combine(_root, "pending", "target.txt"));
        var bytes = RecordBytes(record.Id); var actions = JournalActions();
        var result = actions.InspectRecovery(record.Id);
        Assert.Equal(RecoveryLocationState.Compatible, result.Original.State);
        Assert.Equal(RecoveryLocationState.Missing, result.Destination!.State);
        Assert.Equal(bytes, RecordBytes(record.Id)); Assert.Equal("contenido de prueba", File.ReadAllText(file.FullPath));
        Assert.Equal(0, actions.UndoCount); Assert.Throws<InvalidOperationException>(() => actions.ReviewRecovery(record.Id));
    }

    [Fact]
    public void UncommittedRealMoveIsDiagnosedButNeverPromotedToAReceipt()
    {
        var context = RecordedMove(new JournalWriter { FailWhen = record => record.State == OperationJournalState.Completed });
        var id = context.Entry.JournalId!.Value; var bytes = RecordBytes(id);
        var actions = JournalActions(); var result = actions.InspectRecovery(id);
        Assert.Equal(RecoveryLocationState.Missing, result.Original.State);
        Assert.Equal(RecoveryLocationState.Compatible, result.Destination!.State);
        Assert.Contains("no completa el recibo", result.Summary);
        Assert.Equal(bytes, RecordBytes(id)); Assert.True(File.Exists(context.Entry.ResultPath));
        Assert.Equal(OperationJournalState.Prepared, actions.Journal.Read(id).State);
        Assert.Throws<InvalidOperationException>(() => actions.ReviewRecovery(id)); Assert.False(actions.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AmbiguousOrMissingLocationsRemainUnconfirmed(bool bothMissing)
    {
        var file = CreateFile("pending.txt"); var target = Path.Combine(_root, "target.txt");
        var record = PendingMove(file, target); var bytes = RecordBytes(record.Id);
        if (bothMissing) File.Delete(file.FullPath); else File.Copy(file.FullPath, target);
        var result = JournalActions().InspectRecovery(record.Id);
        Assert.Equal(bothMissing ? RecoveryLocationState.Missing : RecoveryLocationState.Compatible, result.Original.State);
        Assert.Equal(bothMissing ? RecoveryLocationState.Missing : RecoveryLocationState.Changed, result.Destination!.State);
        Assert.Equal(bytes, RecordBytes(record.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DifferentIdentityOrMetadataNeverMatchesTheInitialSnapshot(bool replaceIdentity)
    {
        var file = CreateFile("pending.txt"); var record = PendingMove(file, Path.Combine(_root, "target.txt"));
        if (replaceIdentity)
        {
            File.Move(file.FullPath, file.FullPath + ".held");
            File.Copy(file.FullPath + ".held", file.FullPath);
            File.SetLastWriteTimeUtc(file.FullPath, file.ModifiedUtc);
        }
        else File.AppendAllText(file.FullPath, "changed");
        Assert.Equal(RecoveryLocationState.Changed, JournalActions().InspectRecovery(record.Id).Original.State);
    }

    [Fact]
    public void MissingIdentityAndLockedOrProtectedPathsAreNotReportedAsAbsent()
    {
        var file = CreateFile("pending.txt"); var record = PendingMove(file, Path.Combine(_root, "target.txt"), false);
        var actions = JournalActions();
        Assert.Equal(RecoveryLocationState.Unverifiable, actions.InspectRecovery(record.Id).Original.State);
        using (var held = new FileStream(file.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(RecoveryLocationState.Unavailable, actions.InspectRecovery(record.Id).Original.State);
        var protectedFile = CreateFile("AppData/private.txt");
        var excluded = PendingMove(protectedFile, Path.Combine(_root, "AppData", "target.txt"));
        var inspection = actions.InspectRecovery(excluded.Id);
        Assert.Equal(RecoveryLocationState.Unavailable, inspection.Original.State);
        Assert.Equal(RecoveryLocationState.Unavailable, inspection.Destination!.State);
    }

    [Fact]
    public void IncompleteTrashNeverSearchesOrInventsARecyclePath()
    {
        var file = CreateFile("pending-trash.txt"); var actions = JournalActions();
        var record = actions.Journal.Prepare(ActionType.Trash, file.FullPath, FileActionService.WindowsRecycleBinMarker,
            new(file.SizeBytes, file.CreatedUtc, file.ModifiedUtc, null));
        var bytes = RecordBytes(record.Id);
        File.Delete(file.FullPath); // Own fixture only; no recycle-bin mutation in this test.
        var result = actions.InspectRecovery(record.Id);
        Assert.Null(result.Destination); Assert.Equal(RecoveryLocationState.Missing, result.Original.State);
        Assert.Contains("no inspecciona la Papelera", result.Summary); Assert.Equal(bytes, RecordBytes(record.Id));
    }

    [Fact]
    public void FailedRecordKeepsItsErrorAndRevisionAfterInspection()
    {
        var file = CreateFile("pending.txt"); var record = PendingMove(file, Path.Combine(_root, "target.txt"));
        var actions = JournalActions(); actions.Journal.Fail(record.Id, "Operation interrupted");
        var bytes = RecordBytes(record.Id); var result = actions.InspectRecovery(record.Id);
        Assert.Equal(OperationJournalState.Failed, result.State);
        Assert.Equal(RecoveryLocationState.Compatible, result.Original.State);
        Assert.Equal(bytes, RecordBytes(record.Id)); Assert.Equal("Operation interrupted", actions.Journal.Read(record.Id).Error);
    }

    [Fact]
    public void InterruptedRestoreCanObserveReturnedFileWithoutMarkingItRestored()
    {
        var context = RecordedMove(); var id = context.Entry.JournalId!.Value;
        using (context.Actions.Journal.AcquireLease(id))
            context.Actions.Journal.ChangeStateUnderLease(context.Actions.Journal.Read(id), OperationJournalState.RestorePrepared, context.File.FullPath);
        File.Move(context.Entry.ResultPath, context.File.FullPath);
        var bytes = RecordBytes(id); var result = JournalActions().InspectRecovery(id);
        Assert.Equal(OperationJournalState.RestorePrepared, result.State);
        Assert.Equal(RecoveryLocationState.Compatible, result.Original.State);
        Assert.Equal(RecoveryLocationState.Missing, result.Destination!.State);
        Assert.Equal(bytes, RecordBytes(id));
    }

    [Fact]
    public void NativeOperationHoldsTheRecordLeaseUntilItsResultIsSaved()
    {
        var writer = new JournalWriter();
        writer.AfterWrite = record =>
        {
            if (record.State == OperationJournalState.Completed)
                Assert.Throws<IOException>(() => JournalActions().InspectRecovery(record.Id));
        };
        var context = RecordedMove(writer);
        var plan = JournalActions().ReviewRecovery(context.Entry.JournalId!.Value);
        Assert.Equal(context.Entry.ResultPath, plan.CurrentPath);
    }

    [Fact]
    public async Task PendingReviewNeverEnablesConfirmationAndDisposedWindowCannotAct()
    {
        var file = CreateFile("pending.txt"); var record = PendingMove(file, Path.Combine(_root, "target.txt"));
        var actions = JournalActions(); var bytes = RecordBytes(record.Id);
        var actionVm = new ActionViewModel(actions, new ImpactPreviewService(), new DocumentOrganizerService(), new HistoryStore(Path.Combine(_root, "inspection-history.json")));
        using var model = new RecoveryViewModel(actions, actionVm); await model.RefreshAsync();
        model.Selected = new RecoveryRow(model.Records.Single().Record);
        Assert.False(model.CanReview);
        model.Selected = model.Records.Single(); await model.ReviewAsync();
        Assert.Contains("Diagnóstico de ubicaciones", model.ReviewText); Assert.False(model.CanConfirm);
        model.Dispose(); Assert.False(model.CanReview); await model.ConfirmRestoreAsync(); await model.RefreshAsync();
        Assert.Equal(bytes, RecordBytes(record.Id)); Assert.True(File.Exists(file.FullPath));
    }

    private sealed class DelayedRecoveryReviewer : IRecoveryReviewer
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<OperationRecoveryPlan> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public OperationRecoveryPlan ReviewRecovery(Guid id) { Entered.SetResult(); return Result.Task.GetAwaiter().GetResult(); }
        public OperationRecoveryInspection InspectRecovery(Guid id) => throw new InvalidOperationException("Not used.");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LateReviewOrFailureCannotSurviveCloseOrSelectionRoundTrip(bool close, bool fail)
    {
        var context = RecordedMove(); var actions = JournalActions(); var id = context.Entry.JournalId!.Value;
        var plan = actions.ReviewRecovery(id); var reader = new DelayedRecoveryReviewer();
        var actionVm = new ActionViewModel(actions, new ImpactPreviewService(), new DocumentOrganizerService(), new HistoryStore(Path.Combine(_root, "late-history.json")));
        using var model = new RecoveryViewModel(actions, actionVm, reader); await model.RefreshAsync();
        var row = model.Records.Single(); model.Selected = row;
        var pending = model.ReviewAsync(); await reader.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (close) model.Dispose(); else { model.Selected = null; model.Selected = row; }
        var text = model.ReviewText;
        if (fail) reader.Result.SetException(new IOException("Late failure")); else reader.Result.SetResult(plan);
        await pending;
        Assert.False(model.CanConfirm); Assert.Equal(text, model.ReviewText);
        Assert.False(File.Exists(context.File.FullPath)); Assert.True(File.Exists(context.Entry.ResultPath));
    }
}
