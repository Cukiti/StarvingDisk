using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class FileActionService
{
    private ActionLogEntry ExecuteRecorded(ActionType type, string source, string target, Func<Guid, ActionLogEntry> execute,
        OperationFileSnapshot? snapshot = null)
    {
        EnsureSessionAllowsFileChanges();
        if (snapshot is null)
        {
            var info = new FileInfo(source);
            var storage = new FileStorageInfoReader().Read(source, info.Length);
            snapshot = new(info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc,
                storage.Identity ?? (type == ActionType.DeletePermanently ? storage.PathIdentity : null));
        }
        var record = Journal.Prepare(type, source, target, snapshot); // Must succeed before changing files.
        using var operationLease = Journal.AcquireLease(record.Id);
        ActionLogEntry entry;
        try { EnsureSessionAllowsFileChanges(); entry = execute(record.Id); }
        catch (Exception error)
        {
            try { Journal.FailUnderLease(record.Id, FileActionErrors.Describe(error)); }
            catch (Exception) { /* The durable intent remains unconfirmed; never replace the operation error. */ }
            throw;
        }
        if (type != ActionType.DeletePermanently)
            _undoStack.Push(entry); // Preserve the real result even if its durable commit fails.
        try { Journal.CompleteUnderLease(record.Id, entry); }
        catch (Exception)
        { entry.PersistenceWarning = "Cambio confirmado, pero no se pudo guardar su resultado en el diario. Revisa la actividad y las ubicaciones antes de repetirlo."; }
        return entry;
    }

    private OperationJournalRecord? BeginUndoRecord(OperationJournalRecord? record, ActionLogEntry entry, string path)
    {
        if (record is null) return null;
        return Journal.ChangeStateUnderLease(record with { Result = entry }, OperationJournalState.RestorePrepared, path);
    }
    private void FinishUndoRecord(OperationJournalRecord? record, ActionLogEntry entry, string path)
    {
        if (record is null) return;
        entry.PersistenceWarning = "";
        try { Journal.ChangeStateUnderLease(record, OperationJournalState.Restored, path); }
        catch (Exception error)
        {
            entry.PersistenceWarning = "El archivo se restauró, pero el diario no pudo confirmarlo. Revisa sus ubicaciones antes de intentar otra recuperación.";
            NoteRestoreFailure(record, error);
        }
    }

    private void NoteRestoreFailure(OperationJournalRecord? record, Exception error)
    {
        if (record is null) return;
        try
        {
            var latest = Journal.Read(record.Id);
            var reason = FileActionErrors.Describe(error);
            Journal.ChangeStateUnderLease(latest with { Error = reason[..Math.Min(reason.Length, 2000)] },
                latest.State, latest.RestoredPath);
        }
        catch (Exception) { /* Preserve the last durable state if even the diagnostic cannot be stored. */ }
    }

    public OperationRecoveryPlan ReviewRecovery(Guid id)
    {
        var record = Journal.Read(id);
        if (record.Type == ActionType.DeletePermanently)
            throw new InvalidOperationException("Este registro corresponde a una eliminación permanente. No admite Deshacer ni restauración.");
        if (!CanReviewRecordedResult(record) || record.Result is not { } entry ||
            entry.ResultIdentity is not { } identity || entry.ResultSizeBytes is not { } size || entry.ResultModifiedUtc is not { } modified)
            throw new InvalidOperationException("El registro no contiene un resultado completo y verificable. Revisa manualmente origen, destino o Papelera; no se reanudará automáticamente.");
        _protection.EnsurePathAllowed(record.SourcePath);
        EnsureRestoreDestinationFree(record.SourcePath);
        var decisions = _filePreferences.Load();
        if (FileDecisionService.BlocksChanges(decisions.GetValueOrDefault(record.SourcePath)) ||
            (record.Type == ActionType.Move && FileDecisionService.BlocksChanges(decisions.GetValueOrDefault(entry.ResultPath))))
            throw new InvalidOperationException("Una de las rutas está protegida o pendiente de revisión por tu decisión.");
        var reason = _protection.GetProtectionReason(record.SourcePath, modified, _settingsStore.LoadForAction(), entry.ReviewedRecentFile);
        if (reason is not null) throw new InvalidOperationException(reason);
        if (record.Type == ActionType.Move)
        {
            var projects = _projects.Load();
            if (projects.Assignments.GetValueOrDefault(record.SourcePath) != projects.Assignments.GetValueOrDefault(entry.ResultPath))
                throw new InvalidOperationException("La asignación a proyectos cambió. Revisa los proyectos de ambas ubicaciones antes de restaurar.");
        }
        var info = record.Type == ActionType.Move ? EnsureSourceAllowed(entry.ResultPath, entry.ReviewedRecentFile) : new FileInfo(entry.ResultPath);
        var storage = new FileStorageInfoReader().Read(entry.ResultPath, size);
        if (!info.Exists || info.Length != size || info.LastWriteTimeUtc != modified ||
            (storage.Identity ?? (entry.Transfer is null ? null : storage.PathIdentity)) != identity || storage.LinkCount != 1)
            throw new InvalidOperationException("El archivo actual no coincide con el recibo o no se pudo verificar. Revisa manualmente.");
        var sourceVolume = _volumeIdentity(record.SourcePath);
        var currentVolume = _volumeIdentity(entry.ResultPath);
        if (entry.Transfer is { } transfer)
        {
            if (!SameVolume(transfer.SourceVolume, sourceVolume) || !SameVolume(transfer.DestinationVolume, currentVolume) ||
                !string.Equals(VerifiedVolumeTransfer.ReadFingerprint(entry.ResultPath), transfer.Fingerprint, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Las unidades o el contenido ya no coinciden con la copia verificada.");
        }
        else if (!SameVolume(sourceVolume, currentVolume))
            throw new InvalidOperationException("El traslado anterior no tiene un recibo de copia verificada entre unidades.");
        return new(record.Id, record.Revision, record.Type, entry.ResultPath, record.SourcePath, size, modified, identity)
            { Transfer = entry.Transfer };
    }

    internal static bool CanReviewRecordedResult(OperationJournalRecord record) =>
        record.State == OperationJournalState.Completed ||
        (record.Result?.Transfer is not null && (record.State is OperationJournalState.Prepared or OperationJournalState.Failed ||
            record.State == OperationJournalState.RestorePrepared &&
            string.Equals(record.RestoredPath, record.SourcePath, StringComparison.OrdinalIgnoreCase)));

    private static void EnsureRestoreDestinationFree(string path)
    {
        try
        {
            File.GetAttributes(path);
            throw new IOException("La ubicación de restauración ya está ocupada. No se sobrescribirá ni se elegirá otro destino automáticamente.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    public ActionLogEntry RestoreReviewed(OperationRecoveryPlan reviewed)
    {
        EnsureSessionAllowsFileChanges();
        using var lease = Journal.AcquireLease(reviewed.Id);
        var current = ReviewRecovery(reviewed.Id);
        if (current != reviewed) throw new InvalidOperationException("El registro cambió después de revisarlo. Prepara otra revisión.");
        var record = Journal.Read(reviewed.Id);
        var recordedCreation = current.Type == ActionType.Move ? File.GetCreationTimeUtc(current.CurrentPath) : default;
        var restoring = Journal.ChangeStateUnderLease(record, OperationJournalState.RestorePrepared, current.OriginalPath);
        var entry = record.Result!;
        try
        {
        EnsureSessionAllowsFileChanges();
        if (current.Type == ActionType.Trash)
            WindowsRecycleBinService.Restore(current.OriginalPath, current.CurrentPath, current.SizeBytes, current.ModifiedUtc, current.Identity);
        else
        {
            if (entry.Transfer is { } recordedTransfer)
                EnsureOperationVolumes(current.CurrentPath, current.OriginalPath, recordedTransfer.DestinationVolume, recordedTransfer.SourceVolume);
            var decisions = _filePreferences.Load();
            if (decisions.GetValueOrDefault(current.CurrentPath) == FileDecision.Keep || decisions.GetValueOrDefault(current.OriginalPath) == FileDecision.Keep)
                _filePreferences.Set(current.OriginalPath, FileDecision.Keep);
            _projects.CopyAssignment(current.CurrentPath, current.OriginalPath);
            EnsureSessionAllowsFileChanges();
            Directory.CreateDirectory(Path.GetDirectoryName(current.OriginalPath)!);
            EnsureSessionAllowsFileChanges();
            if (current.Transfer is { } transfer)
                RestoreTransferredFile(entry, current.OriginalPath, transfer, record.Initial);
            else
            {
                RenameVerified(current.CurrentPath, current.OriginalPath,
                    new(current.SizeBytes, recordedCreation, current.ModifiedUtc, current.Identity), entry.ReviewedRecentFile);
                if (VerifyCompletedMove(current.CurrentPath, current.OriginalPath, current.SizeBytes, current.ModifiedUtc,
                        current.Identity) != current.Identity)
                    throw new IOException("La identidad restaurada no coincide con el registro. Revisa ambas ubicaciones antes de otro intento.");
            }
        }
        FinishUndoRecord(restoring, entry, current.OriginalPath);
        var remaining = _undoStack.Where(item => item.JournalId != current.Id).Reverse().ToArray();
        _undoStack.Clear();
        foreach (var item in remaining) _undoStack.Push(item);
        return entry;
        }
        catch (Exception error) { NoteRestoreFailure(restoring, error); throw; }
    }

    private void RestoreTransferredFile(ActionLogEntry entry, string destination, VerifiedTransferReceipt transfer,
        OperationFileSnapshot? restoreMetadata)
    {
        var info = EnsureSourceAllowed(entry.ResultPath, entry.ReviewedRecentFile);
        var storage = new FileStorageInfoReader().Read(entry.ResultPath, info.Length);
        if (info.Length != entry.ResultSizeBytes || info.LastWriteTimeUtc != entry.ResultModifiedUtc ||
            (storage.Identity ?? storage.PathIdentity) != entry.ResultIdentity || storage.LinkCount != 1)
            throw new IOException("La copia cambió después de revisarla. Se conserva en la ubicación actual.");
        var source = new FileItem
        {
            FullPath = info.FullName, Name = info.Name, Extension = info.Extension, SizeBytes = info.Length,
            CreatedUtc = info.CreationTimeUtc, ModifiedUtc = info.LastWriteTimeUtc, StorageInfo = storage
        };
        TransferFile(source, destination, transfer.DestinationVolume, transfer.SourceVolume, transfer.Fingerprint,
            restoreMetadata: restoreMetadata, allowRecent: entry.ReviewedRecentFile);
    }
}
