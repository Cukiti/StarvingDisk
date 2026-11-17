using System.IO;
using System.Security.Cryptography;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class FileActionService
{
    public const string WindowsRecycleBinMarker = "shell:RecycleBinFolder";
    internal const string PermanentDeletionMarker = "starvingdisk:deleted";

    private readonly Stack<ActionLogEntry> _undoStack = new();
    private readonly DocumentOrganizerService _documentOrganizer = new();
    private readonly ProtectionService _protection = new();
    private readonly SettingsStore _settingsStore;
    private readonly FilePreferenceStore _filePreferences;
    private readonly ProjectStore _projects;
    private readonly ApplicationWorkGate _workGate;
    private readonly Func<string, RecycleCapability> _checkRecycle;
    private readonly Func<string, string> _volumeIdentity;
    public OperationJournal Journal { get; }

    public FileActionService(SettingsStore settingsStore, FilePreferenceStore? filePreferences = null, ProjectStore? projects = null,
        OperationJournal? journal = null, ApplicationWorkGate? workGate = null,
        Func<string, RecycleCapability>? checkRecycle = null, Func<string, string>? volumeIdentity = null)
    {
        _settingsStore = settingsStore;
        _filePreferences = filePreferences ?? new FilePreferenceStore();
        _projects = projects ?? new ProjectStore();
        _workGate = workGate ?? ApplicationWorkGate.Process;
        _checkRecycle = checkRecycle ?? new RecycleCapabilityService().Check;
        _volumeIdentity = volumeIdentity ?? ResolveMoveVolume;
        Journal = journal ?? new OperationJournal(Path.Combine(Path.GetDirectoryName(settingsStore.FilePath)!, "operation-journal"));
    }

    public int UndoCount => _undoStack.Count;

    public bool CanStartFileChanges => !_workGate.IsHalted && !_settingsStore.RecoveryRequiresRestart;
    public bool CanUndo => CanStartFileChanges && _undoStack.Count > 0;
    public ActionLogEntry? LastUndoEntry => _undoStack.TryPeek(out var entry) ? entry : null;

    public DocumentOrganizerService Documents => _documentOrganizer;

    private void EnsureSessionAllowsFileChanges()
    {
        _workGate.EnsureRunning();
        if (_settingsStore.RecoveryRequiresRestart)
            throw new InvalidOperationException("Reinicia StarvingDisk antes de modificar archivos después de recuperar ajustes.");
    }

    public string GetDestinationFor(SuggestedAction action)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

        return action switch
        {
            SuggestedAction.MoveToDocuments => Path.Combine(docs, "StarvingDisk"),
            SuggestedAction.MoveToImages => Path.Combine(pictures, "StarvingDisk"),
            SuggestedAction.MoveToVideos => Path.Combine(videos, "StarvingDisk"),
            SuggestedAction.MoveToMusic => Path.Combine(music, "StarvingDisk"),
            SuggestedAction.MoveToArchives => Path.Combine(userProfile, "Archives", "StarvingDisk"),
            _ => docs
        };
    }

    /// <summary>
    /// Destino inteligente: documentos van a subcarpetas (PDF, Facturas, Word…).
    /// </summary>
    public string GetDestinationFor(FileItem file)
    {
        if (file.SuggestedAction == SuggestedAction.MoveToCustom)
            return string.IsNullOrWhiteSpace(file.CustomDestination)
                ? throw new InvalidOperationException("La regla no tiene carpeta destino.")
                : PathTokens.Expand(file.CustomDestination);

        if (file.SuggestedAction == SuggestedAction.MoveToDocuments)
            return _documentOrganizer.GetDestinationFolder(Path.GetDirectoryName(file.FullPath)
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), file);

        return GetDestinationFor(file.SuggestedAction);
    }

    public ActionLogEntry MoveFile(string sourcePath, string destinationFolder) => MoveFile(sourcePath, destinationFolder, null);

    private ActionLogEntry MoveFile(string sourcePath, string destinationFolder, FileItem? reviewed)
    {
        EnsureSourceAllowed(sourcePath);
        _protection.EnsurePathAllowed(destinationFolder);
        var destPath = GetUniquePath(Path.Combine(destinationFolder, Path.GetFileName(sourcePath)));
        return MoveExact(sourcePath, destPath, reviewed);
    }

    public void ValidatePlannedMove(FileItem file, string destinationPath) => ValidatePlannedMove(file, destinationPath, false);

    private void ValidatePlannedMove(FileItem file, string destinationPath, bool allowRecent)
    {
        EnsureSnapshotAllowed(file, allowRecent);
        _protection.EnsurePathAllowed(destinationPath);
        if (File.Exists(destinationPath) || Directory.Exists(destinationPath))
            throw new IOException("El destino ya existe. Prepara una nueva vista previa.");
        if (FileDecisionService.BlocksChanges(_filePreferences.Load().GetValueOrDefault(Path.GetFullPath(destinationPath))))
            throw new InvalidOperationException("El destino está protegido o pendiente de revisión.");
    }

    public ActionLogEntry MovePlannedFile(FileItem file, string destinationPath)
    {
        ValidatePlannedMove(file, destinationPath);
        return MoveExact(file.FullPath, destinationPath, file);
    }

    internal ActionLogEntry MoveManuallyReviewedFile(FileItem file, string destinationPath)
    {
        var allowRecent = file.CanReviewDespiteRecency;
        ValidatePlannedMove(file, destinationPath, allowRecent);
        return MoveExact(file.FullPath, destinationPath, file, allowRecent);
    }

    internal void ValidateLocalOrganizationMove(FileItem file, string destination, string root)
    {
        EnsureLocalOrganizationPolicy(file, destination, root);
        ValidatePlannedMove(file, destination);
    }

    private void EnsureLocalOrganizationPolicy(FileItem file, string destination, string root)
    {
        if (!LocalOrganizationPlanner.IsEligible(file) || (file.StorageInfo?.Identity ?? file.StorageInfo?.PathIdentity) is null ||
            _filePreferences.Load().GetValueOrDefault(file.FullPath) != FileDecision.None ||
            _projects.Load().Assignments.ContainsKey(file.FullPath))
            throw new InvalidOperationException("El archivo perdió su elegibilidad para organización asistida. Revisa de nuevo el inventario.");
        LocalOrganizationPlanner.ValidateMovePaths(root, file.FullPath, destination);
    }

    internal ActionLogEntry MoveLocalOrganizationFile(FileItem file, string destination, string root)
    {
        ValidateLocalOrganizationMove(file, destination, root);
        return MoveExact(file.FullPath, destination, file, verifyOrganization: () => EnsureLocalOrganizationPolicy(file, destination, root));
    }

    private ActionLogEntry MoveExact(string sourcePath, string destPath, FileItem? reviewed, bool allowRecent = false,
        Action? verifyOrganization = null)
    {
        var requestedSource = Path.GetFullPath(sourcePath);
        var requestedDestination = Path.GetFullPath(destPath);
        sourcePath = LocalVolumeAliases.Resolve(requestedSource);
        destPath = LocalVolumeAliases.Resolve(requestedDestination);
        var sourceInfo = EnsureSourceAllowed(sourcePath, allowRecent);
        var originalSize = sourceInfo.Length;
        var originalCreated = sourceInfo.CreationTimeUtc;
        var originalModified = sourceInfo.LastWriteTimeUtc;
        var originalStorage = new FileStorageInfoReader().Read(sourcePath, originalSize);
        var originalIdentity = originalStorage.Identity;
        var observedIdentity = originalIdentity ?? originalStorage.PathIdentity;
        if (reviewed is not null)
            EnsureSnapshotMetadata(reviewed, sourceInfo, observedIdentity);
        _protection.EnsurePathAllowed(destPath);
        var decisions = _filePreferences.Load();
        CheckRequestedDecisions(decisions);
        var sourceVolume = _volumeIdentity(sourcePath);
        var destinationVolume = _volumeIdentity(destPath);
        var snapshot = new OperationFileSnapshot(originalSize, originalCreated, originalModified, originalIdentity);
        return ExecuteRecorded(ActionType.Move, sourcePath, destPath, id =>
        {
            VerifyRequestedPaths();
            EnsureOperationVolumes(sourcePath, destPath, sourceVolume, destinationVolume);
            verifyOrganization?.Invoke();
            // Persist preferences before moving; preserve the original decision as well.
            if (decisions.GetValueOrDefault(sourcePath) == FileDecision.Keep || decisions.GetValueOrDefault(requestedSource) == FileDecision.Keep)
                _filePreferences.Set(destPath, FileDecision.Keep);
            _projects.CopyAssignment(sourcePath, destPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            _protection.EnsurePathAllowed(destPath);
            var current = EnsureSourceAllowed(sourcePath, allowRecent);
            if (current.Length != originalSize || current.CreationTimeUtc != originalCreated ||
                current.LastWriteTimeUtc != originalModified ||
                (originalIdentity is { } expected && new FileStorageInfoReader().Read(sourcePath, originalSize).Identity != expected))
                throw new IOException("El archivo cambió antes de moverlo. Vuelve a analizar.");
            if (!SameVolume(sourceVolume, destinationVolume))
            {
                if (verifyOrganization is not null)
                    throw new IOException("Cambió la unidad del plan. Revisa de nuevo los destinos.");
                var source = VerifiedFileHasher.Capture(sourcePath, originalStorage, reviewed?.Hash);
                if (source.SizeBytes != originalSize || source.CreatedUtc != originalCreated ||
                    source.ModifiedUtc != originalModified)
                    throw new IOException("El origen cambió antes de copiarlo.");
                ActionLogEntry? copy = null;
                TransferFile(source, destPath, sourceVolume, destinationVolume, null, (fingerprint, identity, modified) =>
                {
                    copy = new ActionLogEntry
                    {
                        JournalId = id, Type = ActionType.Move, OriginalPath = sourcePath, ResultPath = destPath,
                        ResultSizeBytes = originalSize, ResultModifiedUtc = modified, ResultIdentity = identity,
                        Transfer = new(sourceVolume, destinationVolume, fingerprint),
                        ReviewedRecentFile = allowRecent
                    };
                    Journal.RecordVerifiedCopyUnderLease(id, copy);
                }, allowRecent: allowRecent, verifyPaths: VerifyRequestedPaths);
                return copy!;
            }
            RenameVerified(sourcePath, destPath, snapshot with { Identity = observedIdentity }, allowRecent, reviewed?.Hash, () =>
            {
                EnsureOperationVolumes(sourcePath, destPath, sourceVolume, destinationVolume);
                VerifyRequestedPaths();
                verifyOrganization?.Invoke();
            });
            return new()
            {
                JournalId = id,
                Type = ActionType.Move,
                OriginalPath = sourcePath,
                ResultPath = destPath,
                ResultSizeBytes = originalSize,
                ResultModifiedUtc = originalModified,
                ResultIdentity = VerifyCompletedMove(sourcePath, destPath, originalSize, originalModified, originalIdentity),
                ReviewedRecentFile = allowRecent
            };
        }, snapshot);

        void VerifyRequestedPaths()
        {
            EnsureAliasUnchanged(requestedSource, sourcePath);
            EnsureAliasUnchanged(requestedDestination, destPath);
            CheckRequestedDecisions(_filePreferences.Load());
        }

        void CheckRequestedDecisions(IReadOnlyDictionary<string, FileDecision> preferences)
        {
            if (FileDecisionService.BlocksChanges(preferences.GetValueOrDefault(requestedSource)) ||
                FileDecisionService.BlocksChanges(preferences.GetValueOrDefault(requestedDestination)) ||
                FileDecisionService.BlocksChanges(preferences.GetValueOrDefault(destPath)))
                throw new InvalidOperationException("Una de las rutas revisadas está protegida o pendiente de revisión.");
        }
    }

    public ActionLogEntry TrashFile(string sourcePath) => TrashFile(sourcePath, null);

    internal ActionLogEntry TrashManuallyReviewedFile(FileItem file)
    {
        var allowRecent = file.CanReviewDespiteRecency;
        EnsureSnapshotAllowed(file, allowRecent);
        return TrashFile(file.FullPath, file, allowRecent);
    }

    private ActionLogEntry TrashFile(string sourcePath, FileItem? reviewed, bool allowRecent = false)
    {
        var requestedPath = Path.GetFullPath(sourcePath);
        sourcePath = LocalVolumeAliases.Resolve(requestedPath);
        var info = CheckTrashPath();
        var storage = new FileStorageInfoReader().Read(sourcePath, info.Length);
        if (storage.Identity is null || storage.LinkCount != 1)
            throw new IOException("Windows no proporcionó una identidad única verificable para enviar el archivo a la Papelera.");
        var file = VerifiedFileHasher.Capture(info, storage, reviewed?.Hash);
        if (reviewed is not null) EnsureSnapshotMetadata(reviewed, info, storage.Identity ?? storage.PathIdentity);
        var snapshot = new OperationFileSnapshot(file.SizeBytes, file.CreatedUtc, file.ModifiedUtc, storage.Identity);

        return ExecuteRecorded(ActionType.Trash, sourcePath, WindowsRecycleBinMarker, id =>
        {
            CheckTrashPath();
            var receipt = WithRetainedDuplicate(reviewed, file, () => WindowsRecycleBinService.SendToRecycleBin(sourcePath, file));
            return new ActionLogEntry
            {
                JournalId = id,
                Type = ActionType.Trash,
                OriginalPath = sourcePath,
                ResultPath = receipt.RecycledPath,
                ResultSizeBytes = receipt.SizeBytes,
                ResultModifiedUtc = receipt.ModifiedUtc,
                ResultIdentity = receipt.Identity,
                ReviewedRecentFile = allowRecent,
                RecycleVolumeRoot = receipt.VolumeRoot
            };
        }, snapshot);

        FileInfo CheckTrashPath()
        {
            EnsureAliasUnchanged(requestedPath, sourcePath);
            if (!string.Equals(requestedPath, sourcePath, StringComparison.OrdinalIgnoreCase))
                EnsureTrashAllowed(requestedPath, allowRecent);
            return EnsureTrashAllowed(sourcePath, allowRecent);
        }
    }

    private FileInfo EnsureTrashAllowed(string sourcePath, bool allowRecent)
    {
        var info = EnsureSourceAllowed(sourcePath, allowRecent);
        if (_filePreferences.Load().GetValueOrDefault(sourcePath) is FileDecision.Keep or FileDecision.Protect or FileDecision.ReviewLater)
            throw new InvalidOperationException("La decisión guardada protege este archivo. Revísala antes de enviarlo a la Papelera.");
        return info;
    }

    internal RecycleCapability CheckRecycle(string path) => _checkRecycle(path);

    internal ActionLogEntry DeletePermanently(FileItem reviewed)
    {
        var allowRecent = reviewed.CanReviewDespiteRecency;
        EnsureSnapshotAllowed(reviewed, allowRecent);
        VerifyPolicy();
        return ExecuteRecorded(ActionType.DeletePermanently, reviewed.FullPath, PermanentDeletionMarker, id => WithRetainedDuplicate(reviewed, reviewed, () =>
        {
            LocalFileDeletion.Delete(reviewed, VerifyPolicy);
            return new ActionLogEntry
            {
                JournalId = id, Type = ActionType.DeletePermanently, OriginalPath = reviewed.FullPath,
                ResultPath = PermanentDeletionMarker, ResultSizeBytes = reviewed.SizeBytes,
                ResultModifiedUtc = reviewed.ModifiedUtc, ResultIdentity = reviewed.StorageInfo?.Identity ?? reviewed.StorageInfo?.PathIdentity,
                ReviewedRecentFile = allowRecent
            };
        }));

        void VerifyPolicy()
        {
            EnsureTrashAllowed(reviewed.FullPath, allowRecent);
            var capability = CheckRecycle(reviewed.FullPath);
            if (capability.CanAttempt || string.IsNullOrWhiteSpace(capability.RootPath))
                throw new InvalidOperationException("Cambió la disponibilidad de la Papelera o no se pudo verificar la unidad. Revisa el archivo nuevamente.");
        }
    }

    private static T WithRetainedDuplicate<T>(FileItem? reviewed, FileItem source, Func<T> action)
    {
        if (reviewed?.DuplicateToRetain is { } retained)
            return VerifiedVolumeTransfer.WithMatchingDuplicate(source, retained, action);
        if (reviewed is { SuggestedAction: SuggestedAction.KeepNewestDuplicate } or { IsDuplicateKeeper: false, DuplicateGroupId: not null })
            throw new IOException("El análisis no identifica la copia que se conservará. Vuelve a analizar los duplicados.");
        return action();
    }

    public ActionLogEntry ApplySuggestion(FileItem file)
    {
        EnsureSnapshotAllowed(file);
        return file.SuggestedAction switch
        {
            SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate => TrashFile(file.FullPath, file),
            SuggestedAction.MoveToCustom => MoveFile(
                file.FullPath,
                string.IsNullOrWhiteSpace(file.CustomDestination)
                    ? throw new InvalidOperationException("La regla no tiene carpeta destino.")
                    : PathTokens.Expand(file.CustomDestination), file),
            SuggestedAction.MoveToDocuments => MoveFile(
                file.FullPath,
                // Organiza junto al archivo (carpeta padre del escaneo)
                _documentOrganizer.GetDestinationFolder(
                    Path.GetDirectoryName(file.FullPath)
                    ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    file), file),
            SuggestedAction.MoveToImages or
            SuggestedAction.MoveToVideos or
            SuggestedAction.MoveToMusic or
            SuggestedAction.MoveToArchives => MoveFile(
                file.FullPath,
                GetDestinationFor(file.SuggestedAction), file),
            _ => throw new InvalidOperationException("Esta acción requiere revisión manual.")
        };
    }

    /// <summary>Mueve un archivo a una carpeta concreta (crea la carpeta si hace falta).</summary>
    public ActionLogEntry MoveToFolder(FileItem file, string destinationFolder)
    {
        EnsureSnapshotAllowed(file);
        var entry = MoveFile(file.FullPath, PathTokens.Expand(destinationFolder), file);
        file.CustomDestination = destinationFolder;
        file.SuggestedAction = SuggestedAction.MoveToCustom;
        return entry;
    }

    private FileInfo EnsureSourceAllowed(string sourcePath, bool allowRecent = false)
    {
        EnsureSessionAllowsFileChanges();
        _protection.EnsurePathAllowed(sourcePath);
        if (FileDecisionService.BlocksChanges(_filePreferences.Load().GetValueOrDefault(Path.GetFullPath(sourcePath))))
            throw new InvalidOperationException("Archivo protegido o pendiente de revisión. Restablece la decisión antes de cambiarlo.");
        var info = new FileInfo(sourcePath);
        if (!info.Exists)
        {
            // FileInfo.Exists folds access and device errors into false. Preserve the real Windows error.
            try { File.GetAttributes(sourcePath); }
            catch (FileNotFoundException) { throw new FileNotFoundException("El archivo ya no existe.", sourcePath); }
            info.Refresh();
            if (!info.Exists) throw new IOException("La ruta ya no corresponde al archivo analizado. Vuelve a analizar.");
        }
        if (new FileStorageInfoReader().Read(sourcePath, info.Length).LinkCount > 1)
            throw new InvalidOperationException("Enlace físico: varias rutas comparten este archivo. Requiere revisión manual.");

        var reason = _protection.GetProtectionReason(sourcePath, info.LastWriteTimeUtc, _settingsStore.LoadForAction(), allowRecent);
        if (reason is not null)
            throw new InvalidOperationException($"Operación bloqueada: {reason}.");
        return info;
    }

    private void EnsureSnapshotAllowed(FileItem file, bool allowRecent = false)
    {
        if (file.UserDecision == FileDecision.ReviewLater)
            throw new InvalidOperationException(FileDecisionService.ReviewLaterReason);
        if (file.IsInventoryOnly || file.IsExternalComparisonReference)
            throw new InvalidOperationException("Esta referencia es de solo lectura. Analiza su ubicación para preparar un cambio.");
        if (file.IsProtected && (!allowRecent || !file.CanReviewDespiteRecency))
            throw new InvalidOperationException($"Archivo protegido: {file.ProtectionReason ?? file.Reason}.");

        var info = EnsureSourceAllowed(file.FullPath, allowRecent);
        var storage = file.StorageInfo?.Identity is not null || file.StorageInfo?.PathIdentity is not null
            ? new FileStorageInfoReader().Read(file.FullPath, info.Length) : null;
        EnsureSnapshotMetadata(file, info, storage?.Identity ?? storage?.PathIdentity);

        if (file.Hash is not null)
        {
            using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            if (!string.Equals(hash, file.Hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("El contenido cambió desde el análisis. Vuelve a escanear.");
        }
    }

    private static void EnsureSnapshotMetadata(FileItem file, FileInfo info, FileIdentity? identity)
    {
        if ((file.StorageInfo?.Identity ?? file.StorageInfo?.PathIdentity) is { } expectedIdentity && identity != expectedIdentity)
            throw new InvalidOperationException("La identidad del archivo cambió o no se pudo verificar. Vuelve a analizar.");
        if (info.Length != file.SizeBytes || info.LastWriteTimeUtc != file.ModifiedUtc ||
            info.CreationTimeUtc != file.CreatedUtc)
            throw new InvalidOperationException("El archivo cambió desde el análisis. Vuelve a escanear antes de aplicar cambios.");
    }

    internal static FileIdentity? VerifyCompletedMove(string sourcePath, string destinationPath,
        long size, DateTime modified, FileIdentity? sourceIdentity)
    {
        // A cross-volume move can succeed at the API boundary while leaving the original in place.
        try
        {
            File.GetAttributes(sourcePath);
            throw new IOException("El origen sigue presente después de mover. Se conservan ambas rutas para revisión.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }

        var result = new FileInfo(destinationPath);
        if (!result.Exists || result.Length != size || result.LastWriteTimeUtc != modified)
            throw new IOException("El destino no coincide con el movimiento esperado. Revisa las dos rutas.");

        var storage = new FileStorageInfoReader().Read(destinationPath, size);
        if (sourceIdentity is { } source && (storage.Identity is not { } target || storage.LinkCount != 1 ||
            (source.Volume == target.Volume && source != target)))
            throw new IOException("No se pudo confirmar la identidad del archivo en el destino. Revisa las dos rutas.");
        return storage.Identity;
    }

    private static string ResolveMoveVolume(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath) ?? throw new IOException("Falta la carpeta del archivo.");
        while (!Directory.Exists(directory))
            directory = Path.GetDirectoryName(directory) ?? throw new IOException("La unidad no está disponible.");
        var probe = new WindowsVolumeSpaceProbe();
        return probe.GetVolumeIdentity(probe.GetVolumeRoot(directory));
    }

    private static bool SameVolume(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void EnsureAliasUnchanged(string requestedPath, string physicalPath)
    {
        if (!string.Equals(LocalVolumeAliases.Resolve(requestedPath), physicalPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La letra de unidad apunta a otra carpeta. Vuelve a revisar las rutas antes de aplicar cambios.");
    }

    private void EnsureOperationVolumes(string source, string destination, string sourceVolume, string destinationVolume)
    {
        if (!SameVolume(sourceVolume, _volumeIdentity(source)) || !SameVolume(destinationVolume, _volumeIdentity(destination)))
            throw new IOException("Cambió una de las unidades revisadas. Se conserva el archivo en su ubicación actual.");
    }

    private void RenameVerified(string source, string destination, OperationFileSnapshot snapshot, bool allowRecent, string? hash = null,
        Action? verifyPolicy = null)
    {
        VerifiedLocalMove.Move(source, destination, snapshot, hash, () =>
        {
            EnsureSourceAllowed(source, allowRecent);
            _protection.EnsurePathAllowed(destination);
            if (FileDecisionService.BlocksChanges(_filePreferences.Load().GetValueOrDefault(destination)))
                throw new InvalidOperationException("La ruta de destino está protegida o pendiente de revisión.");
            verifyPolicy?.Invoke();
        });
    }

    private void TransferFile(FileItem source, string destination, string sourceVolume, string destinationVolume,
        string? fingerprint, Action<string, FileIdentity, DateTime>? persistCopy = null,
        OperationFileSnapshot? restoreMetadata = null, bool allowRecent = false, Action? verifyPaths = null)
    {
        VerifiedVolumeTransfer.Move(source, destination, fingerprint, () =>
        {
            verifyPaths?.Invoke();
            var info = EnsureSourceAllowed(source.FullPath, allowRecent);
            var storage = new FileStorageInfoReader().Read(source.FullPath, info.Length);
            EnsureSnapshotMetadata(source, info, storage.Identity ?? storage.PathIdentity);
            _protection.EnsurePathAllowed(destination);
            EnsureOperationVolumes(source.FullPath, destination, sourceVolume, destinationVolume);
            if (FileDecisionService.BlocksChanges(_filePreferences.Load().GetValueOrDefault(destination)))
                throw new IOException("Cambió la protección del destino. Se conserva el origen.");
        }, persistCopy, restoreMetadata);
    }

    public ActionLogEntry? UndoLast()
    {
        EnsureSessionAllowsFileChanges();
        if (_undoStack.Count == 0)
            return null;

        // Peek primero: solo hacemos Pop si la operación tiene éxito.
        var entry = _undoStack.Peek();
        using var journalLease = entry.JournalId is { } journalId ? Journal.AcquireLease(journalId) : null;
        var journalRecord = entry.JournalId is { } recordId ? Journal.Read(recordId) : null;
        if (journalRecord?.State == OperationJournalState.Restored)
            throw new InvalidOperationException("Esta operación ya fue restaurada según el diario. Revisa sus ubicaciones.");
        _protection.EnsurePathAllowed(entry.OriginalPath);
        var decisions = _filePreferences.Load();
        if (FileDecisionService.BlocksChanges(decisions.GetValueOrDefault(Path.GetFullPath(entry.OriginalPath))) ||
            (entry.Type != ActionType.Trash && FileDecisionService.BlocksChanges(decisions.GetValueOrDefault(Path.GetFullPath(entry.ResultPath)))))
            throw new InvalidOperationException("La ruta de origen o destino está protegida o pendiente de revisión. Restablece esa decisión antes de deshacer.");

        if (entry.Type == ActionType.Trash ||
            string.Equals(entry.ResultPath, WindowsRecycleBinMarker, StringComparison.OrdinalIgnoreCase))
        {
            journalRecord = BeginUndoRecord(journalRecord, entry, entry.OriginalPath);
            try
            {
              EnsureSessionAllowsFileChanges();
            WindowsRecycleBinService.Restore(entry.OriginalPath,
                entry.ResultPath == WindowsRecycleBinMarker ? null : entry.ResultPath,
                entry.ResultSizeBytes, entry.ResultModifiedUtc, entry.ResultIdentity);
            FinishUndoRecord(journalRecord, entry, entry.OriginalPath);
            _undoStack.Pop();
            return entry;
            }
            catch (Exception error) { NoteRestoreFailure(journalRecord, error); throw; }
        }

        if (!File.Exists(entry.ResultPath))
            throw new FileNotFoundException(
                "No se puede deshacer: el archivo de destino ya no existe.",
                entry.ResultPath);

        var current = EnsureSourceAllowed(entry.ResultPath, entry.ReviewedRecentFile);
        var sizeBeforeUndo = current.Length;
        var createdBeforeUndo = current.CreationTimeUtc;
        var modifiedBeforeUndo = current.LastWriteTimeUtc;
        var currentStorage = new FileStorageInfoReader().Read(entry.ResultPath, sizeBeforeUndo);
        if ((entry.ResultSizeBytes is long size && sizeBeforeUndo != size) ||
            (entry.ResultModifiedUtc is DateTime modified && modifiedBeforeUndo != modified) ||
            (entry.ResultIdentity is { } identity &&
                (currentStorage.Identity ?? (entry.Transfer is null ? null : currentStorage.PathIdentity)) != identity))
            throw new InvalidOperationException("El archivo cambió después del movimiento. No se deshará automáticamente; revisa su ubicación actual.");
        var originalDir = Path.GetDirectoryName(entry.OriginalPath);
        _protection.EnsurePathAllowed(entry.ResultPath);
        string restorePath;
        if (entry.Transfer is not null && journalRecord is { State: OperationJournalState.RestorePrepared, RestoredPath: { } pendingPath })
        {
            EnsureRestoreDestinationFree(pendingPath);
            restorePath = pendingPath;
        }
        else restorePath = GetUniquePath(entry.OriginalPath);
        if (FileDecisionService.BlocksChanges(decisions.GetValueOrDefault(Path.GetFullPath(restorePath))))
            throw new InvalidOperationException("La ruta de restauración está protegida o pendiente de revisión.");
        journalRecord = BeginUndoRecord(journalRecord, entry, restorePath);
        try
        {
        EnsureSessionAllowsFileChanges();
        if (entry.Transfer is { } recordedTransfer)
            EnsureOperationVolumes(entry.ResultPath, restorePath, recordedTransfer.DestinationVolume, recordedTransfer.SourceVolume);
        if (!string.IsNullOrEmpty(originalDir)) Directory.CreateDirectory(originalDir);
        if (decisions.GetValueOrDefault(Path.GetFullPath(entry.ResultPath)) == FileDecision.Keep ||
            decisions.GetValueOrDefault(Path.GetFullPath(entry.OriginalPath)) == FileDecision.Keep)
            _filePreferences.Set(restorePath, FileDecision.Keep);
        _projects.CopyAssignment(entry.ResultPath, restorePath);
        EnsureSessionAllowsFileChanges();
        if (entry.Transfer is { } transfer)
            RestoreTransferredFile(entry, restorePath, transfer, journalRecord?.Initial);
        else
        {
            RenameVerified(entry.ResultPath, restorePath, new(sizeBeforeUndo, createdBeforeUndo, modifiedBeforeUndo,
                entry.ResultIdentity ?? currentStorage.Identity ?? currentStorage.PathIdentity), entry.ReviewedRecentFile);
            VerifyCompletedMove(entry.ResultPath, restorePath, sizeBeforeUndo, modifiedBeforeUndo, entry.ResultIdentity);
        }
        FinishUndoRecord(journalRecord, entry, restorePath);
        _undoStack.Pop();
        return entry;
        }
        catch (Exception error) { NoteRestoreFailure(journalRecord, error); throw; }
    }

    public int UndoAll(out List<string> errors)
    {
        errors = [];
        var count = 0;
        while (_undoStack.Count > 0)
        {
            try
            {
                UndoLast();
                count++;
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
                break;
            }
        }
        return count;
    }

    private static string GetUniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            return path;

        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var i = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            i++;
        } while (File.Exists(candidate) || Directory.Exists(candidate));

        return candidate;
    }
}
