using System.ComponentModel;
using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void SimulatedMountReplacementStopsTheMoveBeforeCreatingFolders()
    {
        var original = CreateFile("entrada/archivo.txt", "datos de prueba");
        var destination = Path.Combine(_root, "usb-simulada", "nueva-carpeta");
        var replacementMounted = false;
        var writer = new JournalWriter { AfterWrite = record =>
        {
            if (record.State == OperationJournalState.Prepared) replacementMounted = true;
        } };
        var actions = new FileActionService(_store, PreferenceStore(), journal: new OperationJournal(JournalDirectory, writer),
            volumeIdentity: path => path.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? replacementMounted ? "segunda unidad sustituta" : "segunda unidad original" : "unidad principal");

        var failure = Assert.Throws<IOException>(() => actions.MoveFile(original.FullPath, destination));
        Assert.Contains("Cambió una de las unidades", failure.Message);
        Assert.False(Directory.Exists(destination));
        Assert.Equal("datos de prueba", File.ReadAllText(original.FullPath));
        Assert.Equal(OperationJournalState.Failed, Assert.Single(actions.Journal.List().Records).State);
    }

    [Fact]
    public void SimulatedDisconnectAfterCopyKeepsBothFilesAndTheVerifiedReceipt()
    {
        var original = CreateFile("entrada/archivo.txt", "datos de prueba");
        var removable = Path.Combine(_root, "usb-simulada");
        var target = Path.Combine(removable, original.Name);
        var disconnected = false;
        var writer = new JournalWriter
        {
            AfterWrite = record =>
            {
                if (record is { State: OperationJournalState.Prepared, Result.Transfer: not null }) disconnected = true;
            }
        };
        var actions = OpenSimulatedVolume(removable, () => disconnected, writer);
        Assert.Throws<Win32Exception>(() => actions.MoveFile(original.FullPath, removable));
        Assert.Equal("datos de prueba", File.ReadAllText(original.FullPath));
        Assert.Equal("datos de prueba", File.ReadAllText(target));
        Assert.Equal(0, actions.UndoCount);
        var record = Assert.Single(actions.Journal.List().Records);
        Assert.Equal(OperationJournalState.Failed, record.State);
        Assert.NotNull(record.Result?.Transfer);
        Assert.Contains("Windows 1167", record.Error);

        disconnected = false;
        Assert.Throws<IOException>(() => actions.ReviewRecovery(record.Id));
        var locations = actions.InspectRecovery(record.Id);
        Assert.Equal(RecoveryLocationState.Compatible, locations.Original.State);
        Assert.Equal(RecoveryLocationState.Compatible, locations.Destination?.State);
    }

    [Fact]
    public async Task SimulatedDisconnectBeforeRestoreCopyAllowsAReviewedRetryAfterRestart()
    {
        var original = CreateFile("entrada/archivo.txt", "datos de prueba");
        var removable = Path.Combine(_root, "usb-simulada");
        var disconnected = false;
        var writer = new JournalWriter
        {
            AfterWrite = record =>
            {
                if (record.State == OperationJournalState.RestorePrepared) disconnected = true;
            }
        };
        var actions = OpenSimulatedVolume(removable, () => disconnected, writer);
        var move = actions.MoveFile(original.FullPath, removable);
        var plan = actions.ReviewRecovery(move.JournalId!.Value);
        Assert.Throws<Win32Exception>(() => actions.RestoreReviewed(plan));
        Assert.False(File.Exists(original.FullPath));
        Assert.Equal("datos de prueba", File.ReadAllText(move.ResultPath));
        Assert.Equal(OperationJournalState.RestorePrepared, actions.Journal.Read(plan.Id).State);

        var reopened = OpenSimulatedVolume(removable, () => disconnected);
        Assert.Throws<Win32Exception>(() => reopened.ReviewRecovery(plan.Id));
        Assert.Equal(RecoveryLocationState.Unavailable, reopened.InspectRecovery(plan.Id).Destination?.State);
        var view = new ActionViewModel(reopened, new ImpactPreviewService(), new DocumentOrganizerService(),
            new HistoryStore(Path.Combine(_root, "simulated-recovery-history.json")));
        using var recovery = new RecoveryViewModel(reopened, view);
        await recovery.RefreshAsync();
        recovery.Selected = Assert.Single(recovery.Records);
        await recovery.ReviewAsync();
        Assert.False(recovery.CanConfirm);
        Assert.Contains("Reintento no disponible", recovery.ReviewText);
        disconnected = false;
        var reviewed = reopened.ReviewRecovery(plan.Id);
        Assert.NotEqual(plan.Revision, reviewed.Revision);
        Assert.False(File.Exists(original.FullPath));
        await recovery.ReviewAsync();
        Assert.True(recovery.CanConfirm);
        await recovery.ConfirmRestoreAsync();
        Assert.Equal("datos de prueba", File.ReadAllText(original.FullPath));
        Assert.False(File.Exists(move.ResultPath));
        Assert.Equal(OperationJournalState.Restored, reopened.Journal.Read(plan.Id).State);
    }

    [Fact]
    public void SimulatedDisconnectAfterReturnCopyPreventsAutomaticAlternateRestore()
    {
        var original = CreateFile("entrada/archivo.txt", "datos de prueba");
        var removable = Path.Combine(_root, "usb-simulada");
        var disconnectAfterReturnCopy = false;
        var actions = OpenSimulatedVolume(removable, () => disconnectAfterReturnCopy && File.Exists(original.FullPath));
        var move = actions.MoveFile(original.FullPath, removable);
        var plan = actions.ReviewRecovery(move.JournalId!.Value);
        disconnectAfterReturnCopy = true;
        Assert.Throws<Win32Exception>(() => actions.RestoreReviewed(plan));

        disconnectAfterReturnCopy = false;
        var locations = actions.InspectRecovery(plan.Id);
        Assert.Equal(RecoveryLocationState.Unverifiable, locations.Original.State);
        Assert.Equal(RecoveryLocationState.Compatible, locations.Destination?.State);
        Assert.Throws<IOException>(() => actions.ReviewRecovery(plan.Id));
        Assert.Throws<IOException>(() => actions.UndoLast());
        Assert.Equal([original.FullPath], Directory.GetFiles(Path.GetDirectoryName(original.FullPath)!));
        Assert.Equal("datos de prueba", File.ReadAllText(original.FullPath));
        Assert.Equal("datos de prueba", File.ReadAllText(move.ResultPath));
    }

    [Fact]
    public async Task SimulatedMediaLossDuringPermanentDeletionKeepsTheReviewedFile()
    {
        var original = CreateFile("usb-simulada/archivo.txt", "datos de prueba");
        var reviewed = Assert.Single((await Inventory()).Files, file => file.FullPath == original.FullPath);
        var connected = true;
        var writer = new JournalWriter
        {
            AfterWrite = record =>
            {
                if (record is { Type: ActionType.DeletePermanently, State: OperationJournalState.Prepared }) connected = false;
            }
        };
        var journal = new OperationJournal(JournalDirectory, writer);
        var actions = new FileActionService(_store, PreferenceStore(), journal: journal, checkRecycle: path => connected
            ? new(Path.GetPathRoot(path)!, false, "Simulación de unidad sin Papelera")
            : new("", false, "Simulación de unidad desconectada"));
        Assert.Throws<InvalidOperationException>(() => actions.DeletePermanently(reviewed));
        Assert.Equal("datos de prueba", File.ReadAllText(original.FullPath));
        var failed = Assert.Single(journal.List().Records);
        Assert.Equal(OperationJournalState.Failed, failed.State);
        Assert.Null(failed.Result);
        Assert.Equal(0, actions.UndoCount);
        connected = true;
        writer.AfterWrite = null;
        Assert.Equal(ActionType.DeletePermanently, actions.DeletePermanently(reviewed).Type);
        Assert.False(File.Exists(original.FullPath));
        Assert.Equal(0, actions.UndoCount);
    }

    private FileActionService OpenSimulatedVolume(string root, Func<bool> disconnected, JournalWriter? writer = null) =>
        new(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "journal-projects.json")),
            new OperationJournal(JournalDirectory, writer), volumeIdentity: path =>
            {
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return "unidad principal";
                if (disconnected()) throw new Win32Exception(1167);
                return "unidad extraíble simulada";
            });
}
