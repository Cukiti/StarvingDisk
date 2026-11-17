using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class ActionViewModel
{
    private int _running;
    private bool _workspaceBusy;
    [ObservableProperty] private bool _isExecuting;
    [ObservableProperty] private bool _cancellationRequested;
    [ObservableProperty] private ActionBatchReport? _lastReport;
    public bool HasReport => LastReport is not null;
    public bool HasFailures => LastReport?.Failures.Count > 0;
    public string OperationBytesText => LastReport is not { } report ? "" :
        $"Movidos: {Services.ClassificationService.FormatBytes(report.BytesMoved)} lógicos. " +
        (report.BytesSelectedForTrash > 0 || report.Trashed > 0
            ? $"Seleccionados para papelera: {Services.ClassificationService.FormatBytes(report.BytesSelectedForTrash)} · enviados: {Services.ClassificationService.FormatBytes(report.BytesTrashed)} · sin enviar: {Services.ClassificationService.FormatBytes(Math.Max(0, report.BytesSelectedForTrash - report.BytesTrashed))} lógicos. Mientras permanezcan en papelera siguen ocupando espacio. "
            : "") + (report.DeletedPermanently > 0
            ? $"Eliminados permanentemente: {report.DeletedPermanently} · {Services.ClassificationService.FormatBytes(report.BytesDeletedPermanently)} lógicos. " : "") +
        "No es espacio liberado.";
    public string SpaceObservationText => LastReport?.SpaceObservations.Count > 0
        ? string.Join("\n", LastReport.SpaceObservations.Select(Services.VolumeSpaceText.Describe)) + "\n" + Services.VolumeSpaceText.AttributionNote
        : "Sin mediciones comparables de espacio libre. No se declara espacio recuperado.";
    public bool CanCancelOperation => _actionCts is not null && !CancellationRequested;
    public string OperationState => IsExecuting ? CancellationRequested ? "Cancelando al terminar el archivo actual…" : "Aplicando cambios…" : "Operación terminada";
    private bool CanStartOperation => !IsExecuting && !_workspaceBusy && _actionService.CanStartFileChanges;

    public void SetWorkspaceBusy(bool busy) { _workspaceBusy = busy; NotifyExecutionCommands(); }
    partial void OnIsExecutingChanged(bool value) { OnPropertyChanged(nameof(OperationState)); NotifyExecutionCommands(); }
    partial void OnCancellationRequestedChanged(bool value) => OnPropertyChanged(nameof(OperationState));
    partial void OnLastReportChanged(ActionBatchReport? value)
    {
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(HasFailures));
        OnPropertyChanged(nameof(OperationBytesText));
        OnPropertyChanged(nameof(SpaceObservationText));
    }
    private void NotifyExecutionCommands()
    {
        OnPropertyChanged(nameof(CanRecover));
        OrganizeFolderCommand.NotifyCanExecuteChanged(); EmptyTrashCommand.NotifyCanExecuteChanged();
        DryRunSafeCommand.NotifyCanExecuteChanged(); ApplySafeCommand.NotifyCanExecuteChanged();
        ApplySelectedCommand.NotifyCanExecuteChanged(); UndoCommand.NotifyCanExecuteChanged();
        NotifyTrashSelectionChanged();
    }

    public void CancelActions()
    {
        if (_actionCts is null) return;
        CancellationRequested = true;
        _actionCts.Cancel();
    }

    public Task RunCustomActionAsync(List<FileItemViewModel> items, string folderName) =>
        RunActionsAsync(items, false, $"Organizados en «{folderName}».");

    internal Task RunReviewedMoveAsync(List<FileItemViewModel> items, string folder,
        IReadOnlyList<(FileItemViewModel View, FileItem File)> requests, IReadOnlyDictionary<string, string> destinations) =>
        RunActionsAsync(items, false, $"Organizados en «{folder}».", requests, destinations);

    internal async Task ReviewLocalOrganizationAsync(string root,
        IReadOnlyList<(FileItemViewModel View, FileItem File)> requests, IReadOnlyDictionary<string, string> destinations,
        Func<ImpactPreview, bool> confirm)
    {
        if (!CanStartOperation || requests.Count == 0) return;
        try
        {
            foreach (var request in requests)
                _actionService.ValidateLocalOrganizationMove(request.File, destinations[request.File.FullPath], root);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage(FileActionErrors.Describe(ex)));
            return;
        }

        var preview = _impactService.Build(requests.Select(request => request.File), safeOnly: false,
            destinationResolver: file => destinations[file.FullPath]);
        if (preview.MoveCount != requests.Count || preview.TrashCount != 0) return;
        if (!confirm(preview))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Organización asistida cancelada."));
            return;
        }

        await RunActionsAsync(requests.Select(request => request.View).ToList(), false, "Organización asistida aplicada.",
            requests, destinations, organizationRoot: root);
    }

    private async Task RunActionsAsync(List<FileItemViewModel> items, bool wasSafeBatch, string? successExtra = null,
        IReadOnlyList<(FileItemViewModel View, FileItem File)>? reviewedRequests = null,
        IReadOnlyDictionary<string, string>? reviewedDestinations = null, bool permanentDeletion = false, bool reviewedRemoval = false,
        string? organizationRoot = null)
    {
        if (items.Count == 0) return;
        if (!_actionService.CanStartFileChanges || _workspaceBusy || Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Ya hay una operación activa. Espera a que termine."));
            return;
        }
        using var cancellation = new CancellationTokenSource();
        _actionCts = cancellation;
        CancellationRequested = false;
        IsExecuting = true;
        var successful = new List<FileItemViewModel>();
        var failures = new List<ActionFailure>();
        var moved = 0; var trashed = 0; long movedBytes = 0, trashedBytes = 0;
        var deleted = 0; long deletedBytes = 0;
        var cancelled = false; var warning = ""; var folder = "";
        var total = items.Count;
        long selectedTrashBytes = 0;
        IReadOnlyList<VolumeSpaceObservation> observations = [];
        try
        {
            // Capture the confirmed actions before events or background execution can change the live models.
            var requests = reviewedRequests ?? items.Select(item => (View: item, File: item.Model.SnapshotForAction())).ToArray();
            var removing = requests.Select(request => request.File).Where(file => permanentDeletion ||
                file.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate).ToArray();
            if (!KeepsReviewedCopies(removing))
            {
                warning = RetainedCopyConflict;
                return;
            }
            if (!permanentDeletion)
                selectedTrashBytes = removing.Sum(file => file.SizeBytes);
            var parents = requests.Select(r => System.IO.Path.GetDirectoryName(r.File.FullPath)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            if (parents.Length == 1) folder = parents[0] ?? "";
            WeakReferenceMessenger.Default.Send(new ActionStartedMessage("Preparando cambios…", "Confirmado por ti · cancelar detiene los archivos pendientes"));
            // Do not give Task.Run the token: even an immediate cancellation must publish a final report.
            await Task.Run(() =>
            {
                if (cancellation.IsCancellationRequested) { cancelled = true; return; }
                var paths = new List<string>();
                foreach (var request in requests)
                {
                    paths.Add(request.File.FullPath);
                    if (request.File.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate) continue;
                    try { paths.Add(reviewedDestinations?[request.File.FullPath] ?? _actionService.GetDestinationFor(request.File)); }
                    catch (Exception) { /* The operation itself reports invalid destinations per file. */ }
                }
                var before = _volumeSpace.Capture(paths);
                try
                {
                    for (var index = 0; index < requests.Count; index++)
                    {
                        if (cancellation.IsCancellationRequested) { cancelled = true; break; }
                        var request = requests[index];
                        try
                        {
                            var applied = organizationRoot is not null
                                ? _actionService.MoveLocalOrganizationFile(request.File, reviewedDestinations![request.File.FullPath], organizationRoot)
                                : permanentDeletion ? _actionService.DeletePermanently(request.File)
                                : reviewedRemoval ? _actionService.TrashManuallyReviewedFile(request.File)
                                : reviewedDestinations is null ? _actionService.ApplySuggestion(request.File)
                                : _actionService.MoveManuallyReviewedFile(request.File, reviewedDestinations[request.File.FullPath]);
                            if (applied.PersistenceWarning.Length > 0) warning = (warning + " " + applied.PersistenceWarning).Trim();
                            successful.Add(request.View);
                            if (permanentDeletion)
                            { deleted++; deletedBytes += request.File.SizeBytes; }
                            else if (request.File.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)
                            { trashed++; trashedBytes += request.File.SizeBytes; }
                            else { moved++; movedBytes += request.File.SizeBytes; }
                        }
                        catch (Exception ex) { failures.Add(new(request.File.Name, request.File.FullPath, FileActionErrors.Describe(ex))); }
                        var done = index + 1;
                        if (done == total || done == 1 || done % Math.Max(1, total / 30) == 0)
                            WeakReferenceMessenger.Default.Send(new ActionProgressMessage(done * 100d / total, $"{done} de {total} revisados · {successful.Count} completados"));
                    }
                }
                finally { observations = _volumeSpace.Complete(before); }
            });
        }
        catch (Exception ex) { warning = $"La operación se interrumpió: {ex.Message}"; }
        finally
        {
            var report = new ActionBatchReport(total, moved, trashed, failures.Count, cancelled, movedBytes, trashedBytes, failures.ToArray(), warning,
                organizationRoot is not null ? "Organización asistida" : permanentDeletion ? "Eliminación permanente" : "Aplicar cambios")
                { SpaceObservations = observations, BytesSelectedForTrash = selectedTrashBytes, DeletedPermanently = deleted, BytesDeletedPermanently = deletedBytes };
            try
            {
                _historyStore.Add(new CleanupSession
                {
                    FolderPath = folder,
                    MovedCount = moved, TrashedCount = trashed, FailedCount = failures.Count, BytesMoved = movedBytes,
                    DeletedPermanentlyCount = deleted, BytesDeletedPermanently = deletedBytes,
                    BytesTrashed = trashedBytes, PendingCount = report.Pending, WasCancelled = cancelled,
                    SpaceObservations = observations,
                    BytesSelectedForTrash = selectedTrashBytes,
                    Summary = (cancelled ? "Cancelado · " : "") + (permanentDeletion ? "Eliminación permanente · " : "") + report.Summary
                });
            }
            catch (Exception ex) { report = report with { Warning = (warning + " No se pudo guardar el historial: " + ex.Message).Trim() }; }
            _actionCts = null;
            IsExecuting = false;
            CancellationRequested = false;
            Volatile.Write(ref _running, 0);
            UpdateUndoState();
            LastReport = report;
            var status = (cancelled ? "Cancelado · " : "") + report.Summary +
                (report.Completed > 0 ? permanentDeletion ? ". Eliminación permanente confirmada. No admite Deshacer."
                    : ". Los cambios confirmados conservan Deshacer durante esta sesión."
                    : report.Failed > 0 || report.Warning.Length > 0
                        ? ". No hay cambios confirmados. Revisa las incidencias, el origen y la Papelera."
                        : ". No se aplicaron cambios.");
            if (!cancelled && report.Completed > 0 && report.Failed == 0 && report.Warning.Length == 0 && !string.IsNullOrWhiteSpace(successExtra)) status += " " + successExtra;
            if (!string.IsNullOrWhiteSpace(report.Warning)) status += " " + report.Warning;
            WeakReferenceMessenger.Default.Send(new ActionCompletedMessage(cancelled, report.Completed, report.Failed, successful,
                status, "", wasSafeBatch, report.Failed > 0 || report.Warning.Length > 0,
                $"StarvingDisk · {report.Completed} cambios · {report.Pending} pendientes"));
        }
    }

    private const string RetainedCopyConflict = "La selección incluye una copia que se debe conservar. Desmárcala antes de retirar duplicados.";

    private static bool KeepsReviewedCopies(IReadOnlyCollection<FileItem> removing)
    {
        var paths = removing.Select(file => file.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return removing.All(file => file.DuplicateToRetain is not { } retained || !paths.Contains(retained.Path));
    }
}
