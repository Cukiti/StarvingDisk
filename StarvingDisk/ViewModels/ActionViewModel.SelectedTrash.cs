using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.Views;

namespace StarvingDisk.ViewModels;

public partial class ActionViewModel
{
    internal Func<IReadOnlyList<FileItemViewModel>, UnavailableRecycleChoice>? ChooseUnavailableTrash { get; set; }
    private bool _trashReviewActive;
    public string TrashSelectionHint
    {
        get
        {
            var selected = GetFiles().Where(file => file.IsSelected).ToList();
            if (selected.Count == 0) return "Marca archivos para revisar su envío a la papelera de Windows.";
            if (selected.Any(file => !file.CanSelect || !file.CanSendToRecycleBin))
                return "Desmarca los archivos conservados, protegidos, de solo lectura o pendientes de revisión para preparar la papelera.";
            return $"Revisar {selected.Count} archivo(s) para papelera, incluidas las marcas ocultas por filtros. Deshacer requiere que sigan en ella.";
        }
    }

    public void NotifyTrashSelectionChanged()
    {
        TrashSelectedCommand.NotifyCanExecuteChanged();
        TrashFileCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(TrashSelectionHint));
    }

    private bool CanTrashSelected()
    {
        if (!CanStartOperation || _trashReviewActive) return false;
        var selected = GetFiles().Where(file => file.IsSelected).ToList();
        return selected.Count > 0 && selected.All(file => file.CanSelect && file.CanSendToRecycleBin);
    }

    [RelayCommand(CanExecute = nameof(CanTrashSelected))]
    private async Task TrashSelectedAsync()
    {
        var selected = GetFiles().Where(file => file.IsSelected).ToList();
        if (!CanStartOperation || selected.Count == 0 || selected.Any(file => !file.CanSelect || !file.CanSendToRecycleBin)) return;
        await ReviewTrashAsync(selected);
    }

    private bool CanTrashFile(FileItemViewModel? file) => CanStartOperation && !_trashReviewActive && file?.CanSendToRecycleBin == true;

    [RelayCommand(CanExecute = nameof(CanTrashFile))]
    private async Task TrashFileAsync(FileItemViewModel? file)
    {
        if (!CanTrashFile(file) || !GetFiles().Contains(file!)) return;
        await ReviewTrashAsync([file!]);
    }

    private async Task ReviewTrashAsync(List<FileItemViewModel> selected)
    {
        if (_trashReviewActive) return;
        _trashReviewActive = true;
        NotifyTrashSelectionChanged();
        try { await ConfirmTrashAsync(selected); }
        finally
        {
            _trashReviewActive = false;
            NotifyTrashSelectionChanged();
        }
    }

    private async Task ConfirmTrashAsync(List<FileItemViewModel> selected)
    {
        // Freeze both the action and metadata before review. Keep original views for completion/removal.
        var requests = selected.Select(view =>
        {
            var file = view.Model.SnapshotForAction();
            file.SuggestedAction = SuggestedAction.Trash;
            file.CustomDestination = null;
            file.IsSafeSuggestion = false;
            file.MatchedRuleName = null;
            return (View: view, File: file);
        }).ToArray();
        if (!KeepsReviewedCopies(requests.Select(request => request.File).ToArray()))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage(RetainedCopyConflict));
            return;
        }
        if (ChooseUnavailableTrash is { } choose)
        {
            var capabilities = await Task.Run(() => CheckSelectedRecycle(requests.Select(request => request.File.FullPath)));
            var current = GetFiles().ToHashSet();
            if (!CanStartOperation || selected.Any(file => !current.Contains(file) || !file.CanSendToRecycleBin))
                return;
            if (capabilities.Any(capability => !capability.CanAttempt))
            {
                if (capabilities.Any(capability => string.IsNullOrWhiteSpace(capability.RootPath)))
                {
                    WeakReferenceMessenger.Default.Send(new StatusMessage("No se pudo verificar una de las unidades. Comprueba su conexión y vuelve a analizar."));
                    return;
                }
                if (capabilities.Any(capability => capability.CanAttempt))
                {
                    WeakReferenceMessenger.Default.Send(new StatusMessage("Selecciona por separado archivos de unidades con y sin Papelera, o usa el icono de una fila."));
                    return;
                }
                if (choose(selected) == UnavailableRecycleChoice.Delete && selected.All(file => file.CanSendToRecycleBin))
                    await RunActionsAsync(selected, wasSafeBatch: false, reviewedRequests: requests, permanentDeletion: true);
                return;
            }
        }
        var preview = _impactService.Build(requests.Select(request => request.File), safeOnly: false,
            destinationResolver: _actionService.GetDestinationFor, includeReviewedRecent: true);
        if (!_confirmSelectedTrash(preview))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Envío a papelera cancelado · no se aplicó esta selección."));
            return;
        }
        if (selected.Any(file => !file.CanSendToRecycleBin))
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Cambió la protección de la selección. Revisa los archivos y prepara otra vista previa."));
            return;
        }
        await RunActionsAsync(selected, wasSafeBatch: false,
            successExtra: "Archivos enviados a la papelera de Windows. Puedes deshacer mientras sigan disponibles; vaciarla desde Windows elimina esa posibilidad.",
            reviewedRequests: requests, reviewedRemoval: true);
    }

    private RecycleCapability[] CheckSelectedRecycle(IEnumerable<string> paths)
    {
        var probe = new WindowsVolumeSpaceProbe();
        return paths.DistinctBy(Path.GetDirectoryName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(path =>
            {
                var directory = Path.GetDirectoryName(path);
                if (directory is null) return path;
                try { return probe.GetVolumeRoot(directory); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException)
                {
                    return path;
                }
            }, StringComparer.OrdinalIgnoreCase)
            .Select(_actionService.CheckRecycle).ToArray();
    }

    private static bool ShowSelectedTrashPreview(ImpactPreview preview)
    {
        var window = new PreviewWindow(preview,
            $"Enviar {preview.TrashCount} archivo(s) a papelera",
            "Selección manual · revisa cada archivo y su ruta antes de confirmar.", dryRun: false)
        { Owner = System.Windows.Application.Current.MainWindow };
        return window.ShowDialog() == true && window.Confirmed;
    }
}
