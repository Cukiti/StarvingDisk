using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private sealed class JournalWriter : IOperationJournalWriter
    {
        public Func<OperationJournalRecord, bool>? FailWhen { get; set; }
        public Action<OperationJournalRecord>? AfterWrite { get; set; }
        public void Write(string path, OperationJournalRecord record)
        {
            if (FailWhen?.Invoke(record) == true) throw new IOException("Fallo de persistencia simulado.");
            new AtomicOperationJournalWriter().Write(path, record);
            AfterWrite?.Invoke(record);
        }
    }
    private string JournalDirectory => Path.Combine(_root, "journal-tests");
    private FileActionService JournalActions(OperationJournal? journal = null, FilePreferenceStore? preferences = null) =>
        new(_store, preferences ?? PreferenceStore(), new ProjectStore(Path.Combine(_root, "journal-projects.json")),
            journal ?? new OperationJournal(JournalDirectory));
    private (FileItem File, ActionLogEntry Entry, FileActionService Actions) RecordedMove(JournalWriter? writer = null)
    {
        var file = CreateFile("entrada/archivo.txt", "datos para recuperar");
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        return (file, actions.MoveFile(file.FullPath, Path.Combine(_root, "movidos")), actions);
    }

    [Fact]
    public void JournalIntentIsDurableBeforeFileChangesAndResultFollowsMutation()
    {
        var writer = new JournalWriter();
        var states = new List<OperationJournalState>();
        writer.AfterWrite = record =>
        {
            states.Add(record.State);
            Assert.True(File.Exists(Path.Combine(JournalDirectory, record.Id.ToString("N") + ".json")));
            if (record.State == OperationJournalState.Prepared)
            { Assert.True(File.Exists(record.SourcePath)); Assert.False(File.Exists(record.PlannedPath)); }
            if (record.State == OperationJournalState.Completed)
            { Assert.False(File.Exists(record.SourcePath)); Assert.True(File.Exists(record.Result!.ResultPath)); }
        };
        var context = RecordedMove(writer);
        Assert.Equal(new[] { OperationJournalState.Prepared, OperationJournalState.Completed }, states);
        Assert.NotNull(context.Entry.ResultIdentity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecycleReceiptMustBelongToTheRecordedVolumeAccessPath(bool wrongVolume)
    {
        var journal = new OperationJournal(JournalDirectory);
        var mount = Path.Combine(_root, "montaje");
        var source = Path.Combine(mount, "documentos", "archivo.txt");
        var recycleRoot = wrongVolume ? mount + "2" : mount;
        var modified = DateTime.UtcNow;
        var operation = journal.Prepare(ActionType.Trash, source, FileActionService.WindowsRecycleBinMarker,
            new OperationFileSnapshot(10, modified, modified, null));
        var receipt = new ActionLogEntry
        {
            JournalId = operation.Id,
            Type = ActionType.Trash,
            OriginalPath = source,
            ResultPath = Path.Combine(recycleRoot, "$Recycle.Bin", "$Rtest.txt"),
            ResultSizeBytes = 10,
            ResultModifiedUtc = modified,
            RecycleVolumeRoot = recycleRoot
        };
        if (wrongVolume)
        {
            Assert.Throws<InvalidDataException>(() => journal.Complete(operation.Id, receipt));
            Assert.Equal(OperationJournalState.Prepared, journal.Read(operation.Id).State);
        }
        else
        {
            journal.Complete(operation.Id, receipt);
            Assert.Equal(mount, journal.Read(operation.Id).Result?.RecycleVolumeRoot);
        }
    }

    [Fact]
    public async Task IndividuallyReviewedRecentMoveCanBeRestoredWithoutChangingTheSettings()
    {
        var original = CreateFile("entrada/reciente.txt", "datos");
        File.SetLastWriteTimeUtc(original.FullPath, DateTime.UtcNow);
        _store.Update(settings => settings.ProtectRecentDays = 3);
        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == original.FullPath);
        new ProtectionService().Apply([file], _store.Load());
        var actions = JournalActions();
        var target = Path.Combine(_root, "movidos", original.Name);
        Assert.Throws<InvalidOperationException>(() => actions.MovePlannedFile(file, target));
        var moved = actions.MoveManuallyReviewedFile(file, target);
        Assert.False(File.Exists(original.FullPath));
        Assert.True(moved.ReviewedRecentFile);
        var reopened = JournalActions();
        reopened.RestoreReviewed(reopened.ReviewRecovery(moved.JournalId!.Value));
        Assert.Equal("datos", File.ReadAllText(original.FullPath));
        Assert.False(File.Exists(target));
        Assert.Equal(3, _store.Load().ProtectRecentDays);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifiedTransferCanBeRestoredAfterReopeningAndPreservesNamedStreams(bool sessionUndo)
    {
        var original = CreateFile("entrada/archivo.txt", "contenido de prueba");
        File.WriteAllText(original.FullPath + ":prueba", "datos alternativos");
        var folder = Path.Combine(_root, "otra-unidad");
        var target = Path.Combine(folder, original.Name);
        string Volume(string path) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? "segunda unidad" : "primera unidad";
        FileActionService Open() => new(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "journal-projects.json")),
            new OperationJournal(JournalDirectory), volumeIdentity: Volume);
        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == original.FullPath);
        var actions = Open();
        var entry = actions.MovePlannedFile(file, target);
        Assert.False(File.Exists(original.FullPath));
        Assert.Equal("contenido de prueba", File.ReadAllText(target));
        Assert.Equal("datos alternativos", File.ReadAllText(target + ":prueba"));
        Assert.NotNull(entry.Transfer);
        if (sessionUndo) actions.UndoLast();
        else
        {
            var reopened = Open();
            var plan = reopened.ReviewRecovery(entry.JournalId!.Value);
            Assert.Equal(entry.Transfer, plan.Transfer);
            reopened.RestoreReviewed(plan);
        }
        Assert.Equal("contenido de prueba", File.ReadAllText(original.FullPath));
        Assert.Equal("datos alternativos", File.ReadAllText(original.FullPath + ":prueba"));
        Assert.Equal(file.CreatedUtc, File.GetCreationTimeUtc(original.FullPath));
        Assert.Equal(file.ModifiedUtc, File.GetLastWriteTimeUtc(original.FullPath));
        Assert.False(File.Exists(target));
        Assert.Equal(OperationJournalState.Restored, actions.Journal.Read(entry.JournalId!.Value).State);
    }

    [Fact]
    public void TransferRecoveryRejectsAChangedStreamEvenWhenTheMainFileAndTimestampsMatch()
    {
        var original = CreateFile("entrada/archivo.txt", "archivo");
        File.WriteAllText(original.FullPath + ":prueba", "antes");
        var folder = Path.Combine(_root, "otra-unidad");
        var actions = new FileActionService(_store, PreferenceStore(), volumeIdentity: path =>
            path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? "segunda unidad" : "primera unidad");
        var entry = actions.MoveFile(original.FullPath, folder);
        File.WriteAllText(entry.ResultPath + ":prueba", "nuevo");
        File.SetLastWriteTimeUtc(entry.ResultPath, entry.ResultModifiedUtc!.Value);
        Assert.Throws<InvalidOperationException>(() => actions.ReviewRecovery(entry.JournalId!.Value));
        Assert.Throws<IOException>(() => actions.UndoLast());
        Assert.False(File.Exists(original.FullPath));
        Assert.Equal("archivo", File.ReadAllText(entry.ResultPath));
        Assert.Equal("nuevo", File.ReadAllText(entry.ResultPath + ":prueba"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TransferLeavesRecoverableEvidenceWhenJournalWritesFail(bool failBeforeRemovingOriginal)
    {
        var original = CreateFile("entrada/archivo.txt", "datos");
        var folder = Path.Combine(_root, "otra-unidad");
        var target = Path.Combine(folder, original.Name);
        string Volume(string path) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? "segunda unidad" : "primera unidad";
        var writer = new JournalWriter
        {
            FailWhen = record => record.Result?.Transfer is not null &&
                record.State == (failBeforeRemovingOriginal ? OperationJournalState.Prepared : OperationJournalState.Completed)
        };
        FileActionService Open(IOperationJournalWriter? journalWriter) => new(_store, PreferenceStore(),
            volumeIdentity: Volume, journal: new OperationJournal(JournalDirectory, journalWriter));
        var actions = Open(writer);
        if (failBeforeRemovingOriginal)
        {
            Assert.Throws<IOException>(() => actions.MoveFile(original.FullPath, folder));
            Assert.Equal("datos", File.ReadAllText(original.FullPath));
            Assert.Equal("datos", File.ReadAllText(target));
            Assert.Equal(OperationJournalState.Failed, Assert.Single(actions.Journal.List().Records).State);
            return;
        }

        var result = actions.MoveFile(original.FullPath, folder);
        Assert.NotEmpty(result.PersistenceWarning);
        Assert.False(File.Exists(original.FullPath));
        var reopened = Open(null);
        var pending = Assert.Single(reopened.Journal.List().Records);
        Assert.Equal(OperationJournalState.Prepared, pending.State);
        Assert.Equal(result.Transfer, pending.Result?.Transfer);
        reopened.RestoreReviewed(reopened.ReviewRecovery(pending.Id));
        Assert.Equal("datos", File.ReadAllText(original.FullPath));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void FailedIntentSavePreventsFileMutation()
    {
        var writer = new JournalWriter { FailWhen = r => r.State == OperationJournalState.Prepared };
        var file = CreateFile("archivo.txt");
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        Assert.Throws<IOException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "movidos")));
        Assert.True(File.Exists(file.FullPath));
        Assert.Equal(0, actions.UndoCount);
        Assert.Empty(actions.Journal.List().Records);
    }

    [Theory]
    [InlineData(ActionType.Move)]
    [InlineData(ActionType.Trash)]
    public async Task FileReplacedWhileJournalIsWrittenIsNeverActedOn(ActionType type)
    {
        var original = CreateFile("original.txt", "antes");
        var target = Path.Combine(_root, "destino", original.Name);
        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == original.FullPath);
        file.SuggestedAction = SuggestedAction.Trash;
        var writer = new JournalWriter
        {
            AfterWrite = record =>
            {
                if (record.State != OperationJournalState.Prepared) return;
                File.Move(file.FullPath, Path.Combine(_root, "conservado.txt"));
                File.WriteAllText(file.FullPath, "nuevo");
                File.SetCreationTimeUtc(file.FullPath, file.CreatedUtc);
                File.SetLastWriteTimeUtc(file.FullPath, file.ModifiedUtc);
            }
        };
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        Assert.ThrowsAny<IOException>(() =>
        {
            if (type == ActionType.Move) actions.MovePlannedFile(file, target);
            else actions.ApplySuggestion(file);
        });
        Assert.Equal("nuevo", File.ReadAllText(file.FullPath));
        Assert.Equal("antes", File.ReadAllText(Path.Combine(_root, "conservado.txt")));
        Assert.False(File.Exists(target));
        Assert.Equal(0, actions.UndoCount);
        Assert.Equal(OperationJournalState.Failed, Assert.Single(actions.Journal.List().Records).State);
    }

    [Fact]
    public void LateSourceReplacementDuringVolumeResolutionIsNeverMoved()
    {
        var source = CreateFile("original.txt", "antes");
        var destination = Path.Combine(_root, "destino");
        var saved = Path.Combine(_root, "conservado.txt");
        var replaced = false;
        var actions = new FileActionService(_store, PreferenceStore(), volumeIdentity: _ =>
        {
            if (!replaced)
            {
                replaced = true;
                ReplaceReviewedFile(source.FullPath, saved);
            }
            return "misma unidad";
        });
        Assert.ThrowsAny<IOException>(() => actions.MoveFile(source.FullPath, destination));
        Assert.True(replaced);
        Assert.Equal("nuevo", File.ReadAllText(source.FullPath));
        Assert.Equal("antes", File.ReadAllText(saved));
        Assert.False(File.Exists(Path.Combine(destination, source.Name)));
        Assert.Equal(0, actions.UndoCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateSourceReplacementDuringRestoreIntentIsNeverRestored(bool sessionUndo)
    {
        var writer = new JournalWriter();
        var (file, entry, actions) = RecordedMove(writer);
        var saved = Path.Combine(_root, "conservado.txt");
        writer.AfterWrite = record =>
        {
            if (record.State == OperationJournalState.RestorePrepared && !File.Exists(saved))
                ReplaceReviewedFile(entry.ResultPath, saved);
        };
        Assert.ThrowsAny<IOException>(() =>
        {
            if (sessionUndo) actions.UndoLast();
            else actions.RestoreReviewed(actions.ReviewRecovery(entry.JournalId!.Value));
        });
        Assert.Equal("nuevo", File.ReadAllText(entry.ResultPath).TrimEnd());
        Assert.Equal("datos para recuperar", File.ReadAllText(saved));
        Assert.False(File.Exists(file.FullPath));
        Assert.Equal(1, actions.UndoCount);
    }

    private static void ReplaceReviewedFile(string path, string saved)
    {
        var created = File.GetCreationTimeUtc(path);
        var modified = File.GetLastWriteTimeUtc(path);
        var size = new FileInfo(path).Length;
        File.Move(path, saved);
        File.WriteAllText(path, "nuevo".PadRight(checked((int)size)));
        File.SetCreationTimeUtc(path, created);
        File.SetLastWriteTimeUtc(path, modified);
    }

    [Fact]
    public void VerifiedMoveAndUndoPreserveAnExactLongUnicodePath()
    {
        var file = CreateFile("informe ñ.txt", "datos íntegros");
        var destination = Path.Combine(_root, string.Join(Path.DirectorySeparatorChar,
            Enumerable.Repeat("Sección de documentos clasificados", 8)));
        var target = Path.Combine(destination, file.Name);
        Assert.True(target.Length > 260);
        var actions = JournalActions();

        var receipt = actions.MoveFile(file.FullPath, destination);
        Assert.Equal(target, receipt.ResultPath);
        Assert.Equal("datos íntegros", File.ReadAllText(target));
        Assert.False(File.Exists(file.FullPath));
        Assert.Equal(file.FullPath, actions.UndoLast()?.OriginalPath);
        Assert.Equal("datos íntegros", File.ReadAllText(file.FullPath));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void MoveVerificationRejectsACopyThatLeavesTheOriginalInPlace()
    {
        var file = CreateFile("mover.txt", "datos");
        var copy = Path.Combine(_root, "copia.txt");
        File.Copy(file.FullPath, copy);
        var failure = Assert.Throws<IOException>(() => FileActionService.VerifyCompletedMove(file.FullPath, copy,
            file.SizeBytes, file.ModifiedUtc, null));
        Assert.Contains("origen sigue presente", failure.Message);
        Assert.Equal("datos", File.ReadAllText(file.FullPath));
        Assert.Equal("datos", File.ReadAllText(copy));
    }

    [Fact]
    public void AKeepDecisionSavedWhilePreparingTrashPreventsTheNativeOperation()
    {
        var source = CreateFile("conservar.txt");
        var preferences = PreferenceStore();
        var writer = new JournalWriter
        {
            AfterWrite = record =>
            {
                if (record.State == OperationJournalState.Prepared)
                    preferences.Set(source.FullPath, FileDecision.Keep);
            }
        };
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer), preferences);
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(source.FullPath));
        Assert.True(File.Exists(source.FullPath));
        Assert.Equal(0, actions.UndoCount);
    }

    [Fact]
    public void FailedResultSaveDoesNotHideAppliedMoveOrLoseSessionUndo()
    {
        var writer = new JournalWriter { FailWhen = r => r.State == OperationJournalState.Completed };
        var context = RecordedMove(writer);
        Assert.False(File.Exists(context.File.FullPath));
        Assert.True(File.Exists(context.Entry.ResultPath));
        Assert.NotEmpty(context.Entry.PersistenceWarning);
        Assert.Equal(1, context.Actions.UndoCount);
        Assert.Equal(OperationJournalState.Prepared, context.Actions.Journal.Read(context.Entry.JournalId!.Value).State);
        var restarted = JournalActions();
        Assert.Throws<InvalidOperationException>(() => restarted.ReviewRecovery(context.Entry.JournalId.Value));
        writer.FailWhen = null;
        context.Actions.UndoLast();
        Assert.True(File.Exists(context.File.FullPath));
        Assert.Equal(OperationJournalState.Restored, context.Actions.Journal.Read(context.Entry.JournalId.Value).State);
    }

    [Fact]
    public void MoveConflictIsRecordedWithoutOverwritingEitherFile()
    {
        var writer = new JournalWriter
        {
            AfterWrite = r =>
            {
                if (r.State != OperationJournalState.Prepared) return;
                Directory.CreateDirectory(Path.GetDirectoryName(r.PlannedPath)!);
                File.WriteAllText(r.PlannedPath, "destino ocupado");
            }
        };
        var file = CreateFile("archivo.txt", "origen intacto");
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        Assert.Throws<IOException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "movidos")));
        var record = Assert.Single(actions.Journal.List().Records);
        Assert.Equal(OperationJournalState.Failed, record.State);
        Assert.Equal("origen intacto", File.ReadAllText(file.FullPath));
        Assert.Equal("destino ocupado", File.ReadAllText(record.PlannedPath));
    }

    [Fact]
    public void NewServiceInstanceDoesNotRestoreUntilReviewedAndExplicitlyApplied()
    {
        var context = RecordedMove();
        var restarted = JournalActions();
        Assert.Equal(0, restarted.UndoCount);
        Assert.False(File.Exists(context.File.FullPath));
        var plan = restarted.ReviewRecovery(context.Entry.JournalId!.Value);
        Assert.False(File.Exists(context.File.FullPath));
        restarted.RestoreReviewed(plan);
        Assert.Equal("datos para recuperar", File.ReadAllText(context.File.FullPath));
        Assert.False(File.Exists(context.Entry.ResultPath));
        Assert.Equal(OperationJournalState.Restored, restarted.Journal.Read(plan.Id).State);
        Assert.Throws<InvalidOperationException>(() => JournalActions().ReviewRecovery(plan.Id));
        Assert.Throws<InvalidOperationException>(() => context.Actions.UndoLast());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedIntentIsNeverInferredOrReplayedAutomatically(bool physicallyMoved)
    {
        var file = CreateFile("archivo.txt");
        var target = Path.Combine(_root, "destino.txt");
        var journal = new OperationJournal(JournalDirectory);
        var info = new FileInfo(file.FullPath);
        var record = journal.Prepare(ActionType.Move, file.FullPath, target,
            new(info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc, new FileStorageInfoReader().Read(file.FullPath, info.Length).Identity));
        if (physicallyMoved) File.Move(file.FullPath, target);
        var restarted = JournalActions();
        Assert.Throws<InvalidOperationException>(() => restarted.ReviewRecovery(record.Id));
        Assert.Equal(physicallyMoved, File.Exists(target));
        Assert.Equal(!physicallyMoved, File.Exists(file.FullPath));
        Assert.Equal(OperationJournalState.Prepared, restarted.Journal.Read(record.Id).State);
    }

    [Fact]
    public void DestinationAppearingAfterReviewBlocksRecoveryWithoutOverwriting()
    {
        var context = RecordedMove();
        var restarted = JournalActions();
        var plan = restarted.ReviewRecovery(context.Entry.JournalId!.Value);
        File.WriteAllText(context.File.FullPath, "nuevo archivo del usuario");
        Assert.Throws<IOException>(() => restarted.RestoreReviewed(plan));
        Assert.Equal("nuevo archivo del usuario", File.ReadAllText(context.File.FullPath));
        Assert.True(File.Exists(context.Entry.ResultPath));
        Assert.Equal(OperationJournalState.Completed, restarted.Journal.Read(plan.Id).State);
    }

    [Fact]
    public void FileEditedAfterReviewIsNotRecoveredUsingStaleMetadata()
    {
        var context = RecordedMove();
        var restarted = JournalActions();
        var plan = restarted.ReviewRecovery(context.Entry.JournalId!.Value);
        File.AppendAllText(context.Entry.ResultPath, "cambios del usuario");
        Assert.Throws<InvalidOperationException>(() => restarted.RestoreReviewed(plan));
        Assert.False(File.Exists(context.File.FullPath));
    }

    [Fact]
    public void ProtectionAddedAfterReviewIsRespected()
    {
        var preferences = PreferenceStore();
        var file = CreateFile("archivo.txt");
        var actions = JournalActions(preferences: preferences);
        var entry = actions.MoveFile(file.FullPath, Path.Combine(_root, "movidos"));
        var plan = actions.ReviewRecovery(entry.JournalId!.Value);
        preferences.Set(file.FullPath, FileDecision.Protect);
        Assert.Throws<InvalidOperationException>(() => actions.RestoreReviewed(plan));
        Assert.True(File.Exists(entry.ResultPath));
    }

    [Fact]
    public void ProjectReassignmentAfterReviewBlocksRecovery()
    {
        var store = new ProjectStore(Path.Combine(_root, "journal-projects.json"));
        var first = store.Create("Original", ProjectKind.Personal, Path.Combine(_root, "proyecto-original"));
        var second = store.Create("Nuevo", ProjectKind.Personal, Path.Combine(_root, "proyecto-nuevo"));
        var file = CreateFile("archivo.txt");
        store.Assign([file.FullPath], first.Id);
        var actions = JournalActions();
        var entry = actions.MoveFile(file.FullPath, Path.Combine(_root, "movidos"));
        var plan = actions.ReviewRecovery(entry.JournalId!.Value);
        store.Assign([entry.ResultPath], second.Id);
        Assert.Throws<InvalidOperationException>(() => actions.RestoreReviewed(plan));
        Assert.True(File.Exists(entry.ResultPath));
        Assert.False(File.Exists(file.FullPath));
    }

    [Fact]
    public void ReplacedFileWithPreservedLengthAndDatesFailsIdentityCheck()
    {
        var context = RecordedMove();
        var actions = JournalActions();
        var plan = actions.ReviewRecovery(context.Entry.JournalId!.Value);
        var movedInfo = new FileInfo(context.Entry.ResultPath);
        var created = movedInfo.CreationTimeUtc;
        File.Move(context.Entry.ResultPath, context.Entry.ResultPath + ".anterior");
        File.WriteAllText(context.Entry.ResultPath, "datos para recuperar");
        File.SetCreationTimeUtc(context.Entry.ResultPath, created);
        File.SetLastWriteTimeUtc(context.Entry.ResultPath, plan.ModifiedUtc);
        Assert.Throws<InvalidOperationException>(() => actions.RestoreReviewed(plan));
        Assert.False(File.Exists(context.File.FullPath));
    }

    [Fact]
    public void ChangedJournalRevisionRequiresAnotherReview()
    {
        var context = RecordedMove();
        var plan = context.Actions.ReviewRecovery(context.Entry.JournalId!.Value);
        using (context.Actions.Journal.AcquireLease(plan.Id))
            context.Actions.Journal.ChangeStateUnderLease(context.Actions.Journal.Read(plan.Id), OperationJournalState.Completed);
        Assert.Throws<InvalidOperationException>(() => context.Actions.RestoreReviewed(plan));
        Assert.False(File.Exists(context.File.FullPath));
    }

    [Fact]
    public void ConcurrentLeaseBlocksASecondRecovery()
    {
        var context = RecordedMove();
        var plan = context.Actions.ReviewRecovery(context.Entry.JournalId!.Value);
        using var lease = context.Actions.Journal.AcquireLease(plan.Id);
        Assert.Throws<IOException>(() => JournalActions().RestoreReviewed(plan));
        Assert.True(File.Exists(context.Entry.ResultPath));
    }

    [Fact]
    public void FailedRestoreIntentWriteLeavesFileInPlace()
    {
        var writer = new JournalWriter();
        var context = RecordedMove(writer);
        var plan = context.Actions.ReviewRecovery(context.Entry.JournalId!.Value);
        writer.FailWhen = r => r.State == OperationJournalState.RestorePrepared;
        Assert.Throws<IOException>(() => context.Actions.RestoreReviewed(plan));
        Assert.True(File.Exists(context.Entry.ResultPath));
        Assert.False(File.Exists(context.File.FullPath));
        Assert.Equal(OperationJournalState.Completed, context.Actions.Journal.Read(plan.Id).State);
    }

    [Fact]
    public void FailedRestoreCommitPreservesRestoredFileAndMarksUncertainty()
    {
        var writer = new JournalWriter();
        var context = RecordedMove(writer);
        var plan = context.Actions.ReviewRecovery(context.Entry.JournalId!.Value);
        writer.FailWhen = r => r.State == OperationJournalState.Restored;
        var restored = context.Actions.RestoreReviewed(plan);
        Assert.True(File.Exists(context.File.FullPath));
        Assert.NotEmpty(restored.PersistenceWarning);
        Assert.Equal(OperationJournalState.RestorePrepared, context.Actions.Journal.Read(plan.Id).State);
        Assert.Throws<InvalidOperationException>(() => JournalActions().ReviewRecovery(plan.Id));
    }

    [Fact]
    public void RestoreFailurePersistsItsDiagnosticWithoutOverwritingConflictingFile()
    {
        var writer = new JournalWriter();
        var context = RecordedMove(writer);
        var plan = context.Actions.ReviewRecovery(context.Entry.JournalId!.Value);
        writer.AfterWrite = record =>
        {
            if (record.State == OperationJournalState.RestorePrepared && record.Error.Length == 0)
                File.WriteAllText(context.File.FullPath, "conflicto creado después de revisar");
        };
        Assert.Throws<IOException>(() => context.Actions.RestoreReviewed(plan));
        var saved = context.Actions.Journal.Read(plan.Id);
        Assert.Equal(OperationJournalState.RestorePrepared, saved.State);
        Assert.NotEmpty(saved.Error);
        Assert.Equal("conflicto creado después de revisar", File.ReadAllText(context.File.FullPath));
        Assert.True(File.Exists(context.Entry.ResultPath));
    }

    [Theory]
    [InlineData("{corrupto")]
    [InlineData("null")]
    [InlineData("[null]")]
    public void CorruptHistoryIsReportedAndNeverOverwritten(string json)
    {
        var path = Path.Combine(_root, "history-corrupt.json");
        File.WriteAllText(path, json);
        var store = new HistoryStore(path);
        Assert.Empty(store.Load());
        Assert.NotNull(store.ReadError);
        var error = Record.Exception(() => store.Add(new CleanupSession()));
        Assert.True(error is JsonException or InvalidDataException);
        Assert.Equal(json, File.ReadAllText(path));
    }

    [Fact]
    public void HistoryReplacementKeepsValidBackupAndClearDoesNotDeleteJournal()
    {
        var context = RecordedMove();
        var path = Path.Combine(_root, "history-atomic.json");
        var store = new HistoryStore(path);
        store.Add(new CleanupSession { Summary = "primero" });
        store.Add(new CleanupSession { Summary = "segundo" });
        Assert.Equal("primero", Assert.Single(new HistoryStore(path + ".bak").Load()).Summary);
        Assert.Equal(2, store.Load().Count);
        store.Clear();
        Assert.Empty(store.Load());
        Assert.False(File.Exists(path + ".bak"));
        Assert.Equal(OperationJournalState.Completed, context.Actions.Journal.Read(context.Entry.JournalId!.Value).State);
    }

    [Fact]
    public void FailedAtomicReplacementKeepsOriginalBytesAndCleansItsTemporaryFile()
    {
        var path = Path.Combine(_root, "atomic.json");
        AtomicJsonFile.Write(path, new { Value = "original" });
        var original = File.ReadAllText(path);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => AtomicJsonFile.Write(path, new { Value = "nuevo" }));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_root, "atomic.json.*.tmp"));
    }

    [Fact]
    public void ConcurrentHistoryWriterFailsWithoutDroppingEntries()
    {
        var path = Path.Combine(_root, "history-lock.json");
        var first = new HistoryStore(path);
        first.Add(new CleanupSession { Summary = "existente" });
        using (AtomicJsonFile.AcquireLock(path + ".lock"))
            Assert.Throws<IOException>(() => new HistoryStore(path).Add(new CleanupSession { Summary = "otro" }));
        Assert.Equal("existente", Assert.Single(first.Load()).Summary);
    }

    [Fact]
    public void OversizedAtomicWriteDoesNotReplaceReadableData()
    {
        var path = Path.Combine(_root, "bounded.json");
        AtomicJsonFile.Write(path, new { Value = "original" });
        var before = File.ReadAllText(path);
        Assert.Throws<InvalidDataException>(() => AtomicJsonFile.Write(path, new { Value = new string('X', 1000) }, maxBytes: 100));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_root, "bounded.json.*.tmp"));
    }

    [Fact]
    public void OversizedUnicodeIntentIsRejectedBeforeItCanBecomeAnUnreadableJournal()
    {
        var directory = @"C:\" + string.Join("\\", Enumerable.Repeat(new string('界', 100), 300));
        var journal = new OperationJournal(JournalDirectory);
        Assert.Throws<InvalidDataException>(() => journal.Prepare(ActionType.Move, directory + @"\a.txt", directory + @"\b.txt",
            new(1, DateTime.UtcNow, DateTime.UtcNow, null)));
        Assert.Empty(journal.List().Records);
    }

    [Theory]
    [InlineData("SchemaVersion")]
    [InlineData("ResultPath")]
    public void UnsupportedOrAlteredJournalRecordsAreListedAsIssuesWithoutFallback(string field)
    {
        var context = RecordedMove();
        var id = context.Entry.JournalId!.Value;
        var path = Path.Combine(JournalDirectory, id.ToString("N") + ".json");
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        if (field == "SchemaVersion") json["SchemaVersion"] = 999;
        else json["Result"]!["ResultPath"] = Path.Combine(_root, "otra-ruta.txt");
        File.WriteAllText(path, json.ToJsonString());
        var listing = context.Actions.Journal.List();
        Assert.Empty(listing.Records);
        Assert.True(listing.IsPartial);
        Assert.NotEmpty(listing.Issues);
        Assert.Throws<InvalidDataException>(() => context.Actions.ReviewRecovery(id));
        Assert.True(File.Exists(context.Entry.ResultPath));
    }

    [Fact]
    public async Task RecoveryUiRequiresReviewAndConfirmationAndInvalidatesChangedSelection()
    {
        var context = RecordedMove();
        var second = CreateFile("entrada/otro.txt");
        context.Actions.MoveFile(second.FullPath, Path.Combine(_root, "movidos"));
        var restarted = JournalActions();
        var actionVm = new ActionViewModel(restarted, new ImpactPreviewService(), new DocumentOrganizerService(),
            new HistoryStore(Path.Combine(_root, "history-ui.json")));
        using var vm = new RecoveryViewModel(restarted, actionVm);
        await vm.RefreshAsync();
        vm.Selected = vm.Records.Single(r => r.Record.Id == context.Entry.JournalId);
        Assert.False(vm.CanConfirm);
        await vm.ConfirmRestoreAsync();
        Assert.False(File.Exists(context.File.FullPath));
        await vm.ReviewAsync();
        Assert.True(vm.CanConfirm);
        vm.Selected = vm.Records.Single(r => r.Record.Id != context.Entry.JournalId);
        Assert.False(vm.CanConfirm);
        vm.Selected = vm.Records.Single(r => r.Record.Id == context.Entry.JournalId);
        await vm.ReviewAsync();
        await vm.ConfirmRestoreAsync();
        Assert.True(File.Exists(context.File.FullPath));
        Assert.False(vm.CanConfirm);
        Assert.Equal("Recuperación revisada", actionVm.LastReport!.Operation);
    }

    [Fact]
    public void NativeRecycleReceiptSurvivesServiceRestartAndRestoresOnlyItsOwnFile()
    {
        var file = CreateFile("recibo-" + Guid.NewGuid().ToString("N") + ".txt", "prueba aislada entre sesiones");
        var actions = JournalActions();
        var entry = actions.TrashFile(file.FullPath);
        try
        {
            var restarted = JournalActions();
            Assert.Equal(0, restarted.UndoCount);
            var plan = restarted.ReviewRecovery(entry.JournalId!.Value);
            Assert.False(File.Exists(file.FullPath));
            restarted.RestoreReviewed(plan);
            Assert.Equal("prueba aislada entre sesiones", File.ReadAllText(file.FullPath));
            Assert.Equal(OperationJournalState.Restored, restarted.Journal.Read(plan.Id).State);
        }
        finally
        {
            if (!File.Exists(file.FullPath) && File.Exists(entry.ResultPath))
                WindowsRecycleBinService.Restore(file.FullPath, entry.ResultPath, entry.ResultSizeBytes, entry.ResultModifiedUtc, entry.ResultIdentity);
        }
    }
}
