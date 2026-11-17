using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.Views;
using Application = System.Windows.Application;

namespace StarvingDisk.ViewModels;

public partial class ActionViewModel : ObservableObject
{
    private readonly FileActionService _actionService;
    private readonly ImpactPreviewService _impactService;
    private readonly DocumentOrganizerService _documentOrganizer;
    private readonly HistoryStore _historyStore;
    private readonly VolumeSpaceService _volumeSpace;
    private readonly Func<ImpactPreview, bool> _confirmSelectedTrash;
    private CancellationTokenSource? _actionCts;

    [ObservableProperty]
    private int _undoCount;

    [ObservableProperty]
    private string _undoBadgeText = "sin pila";

    [ObservableProperty]
    private string _undoToolTip = "Nada que deshacer todavía · Ctrl+Z tras organizar o liberar";

    public ActionViewModel(
        FileActionService actionService,
        ImpactPreviewService impactService,
        DocumentOrganizerService documentOrganizer,
        HistoryStore historyStore,
        VolumeSpaceService? volumeSpace = null,
        Func<ImpactPreview, bool>? confirmSelectedTrash = null)
    {
        _actionService = actionService;
        _impactService = impactService;
        _documentOrganizer = documentOrganizer;
        _historyStore = historyStore;
        _volumeSpace = volumeSpace ?? new VolumeSpaceService();
        _confirmSelectedTrash = confirmSelectedTrash ?? ShowSelectedTrashPreview;
    }

    private List<FileItemViewModel> GetFiles()
    {
        var msg = new RequestFilesMessage();
        WeakReferenceMessenger.Default.Send(msg);
        return msg.HasReceivedResponse ? msg.Response : new List<FileItemViewModel>();
    }

    private List<FileItemViewModel> GetSafeFiles()
    {
        return GetFiles().Where(f => f.IsSafeSuggestion && f.CanApply).ToList();
    }

    [RelayCommand(CanExecute = nameof(CanOrganizeFolder))]
    private void OrganizeFolder()
    {
        if (!CanStartOperation) return;
        var allItems = GetFiles();
        if (allItems.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Primero escanea (Ctrl+E o Enter) Documentos o Descargas · luego Organizar (Ctrl+O)."));
            return;
        }

        var movable = allItems.Where(f => f.CanApply &&
            f.SuggestedAction is not (SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)).ToList();
        if (movable.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("No hay archivos que organizar ahora mismo. Revisa la lista o la papelera."));
            return;
        }

        var preview = _impactService.Build(movable.Select(i => i.Model), safeOnly: false, destinationResolver: _actionService.GetDestinationFor);
        var n = movable.Count;
        var window = new PreviewWindow(
            preview,
            n == 1 ? "Organizar 1 archivo" : $"Organizar {n} archivos",
            "Clasificación automática en PDF, Word, Apps… · nada a la papelera · Ctrl+Z deshace · 100% local.",
            dryRun: false)
        {
            Owner = Application.Current.MainWindow
        };

        if (window.ShowDialog() != true || !window.Confirmed)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Organización cancelada · nada se ha tocado · 100% local."));
            return;
        }

        _ = RunActionsAsync(
            movable,
            wasSafeBatch: true,
            successExtra: "Organización completa · «Ver resultado» abre PDF, Word, Apps… · Ctrl+Z deshace.");
    }

    private bool CanOrganizeFolder() => CanStartOperation && GetFiles().Any(f => f.CanApply &&
        f.SuggestedAction is not (SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate));

    [RelayCommand(CanExecute = nameof(CanEmptyTrash))]
    private void EmptyTrash()
    {
        if (!CanStartOperation) return;
        var allItems = GetFiles();
        var trashable = allItems
            .Where(f => f.CanApply && f.Model.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)
            .ToList();

        if (trashable.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("No hay basura lista. Revisa la lista avanzada para marcar manualmente."));
            return;
        }

        var preview = _impactService.Build(trashable.Select(i => i.Model), safeOnly: false, destinationResolver: _actionService.GetDestinationFor);
        var bytes = ClassificationService.FormatBytes(preview.BytesLiberable);
        var window = new PreviewWindow(
            preview,
            trashable.Count == 1 ? $"Papelera de Windows · 1 archivo · {bytes}" : $"Papelera de Windows · {trashable.Count} archivos · {bytes}",
            "Se enviarán a la papelera · no requiere cuenta · 100% local · Ctrl+Z deshace.",
            dryRun: false)
        {
            Owner = Application.Current.MainWindow
        };

        if (window.ShowDialog() != true || !window.Confirmed)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Envío a papelera cancelado · nada se ha modificado."));
            return;
        }

        _ = RunActionsAsync(
            trashable,
            wasSafeBatch: true,
            successExtra: "Archivos enviados a la papelera. Deshacer depende de que sigan disponibles; el espacio no se declara liberado.");
    }

    private bool CanEmptyTrash() => CanStartOperation;

    [RelayCommand(CanExecute = nameof(CanApplySafe))]
    private void DryRunSafe()
    {
        if (!CanStartOperation) return;
        var safeFiles = GetSafeFiles();
        if (safeFiles.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("No hay acciones seguras que simular. Prueba «Organizar carpeta» o la lista avanzada."));
            return;
        }

        var preview = _impactService.Build(safeFiles.Select(i => i.Model), safeOnly: true, destinationResolver: _actionService.GetDestinationFor);
        var liberable = ClassificationService.FormatBytes(preview.BytesLiberable);
        var actions = preview.TrashCount + preview.MoveCount;
        var window = new PreviewWindow(
            preview,
            actions == 1 ? $"Simulación · 1 acción · {liberable}" : $"Simulación · {actions} acciones · {liberable}",
            "Modo ensayo · ningún archivo se mueve ni se borra · 100% local · confía antes de aplicar.",
            dryRun: true)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();

        _historyStore.Add(new CleanupSession
        {
            FolderPath = string.Empty, // Se llenará en ActionCompletedMessage? O pedimos folder path?
            MovedCount = preview.MoveCount,
            TrashedCount = preview.TrashCount,
            BytesMoved = preview.BytesToMove,
            BytesTrashed = preview.BytesToTrash,
            WasDryRun = true,
            Summary = $"Simulación · sin cambios · {actions} acciones · ~{liberable}"
        });

        WeakReferenceMessenger.Default.Send(new ActionCompletedMessage(
            cancelled: false, successCount: 0, failedCount: 0, new List<FileItemViewModel>(),
            statusText: $"Simulación lista · ~{liberable} · nada se ha tocado · 100% local.",
            summaryText: "",
            wasSafeBatch: true, hasErrors: false));
    }

    [RelayCommand(CanExecute = nameof(CanApplySafe))]
    private void ApplySafe()
    {
        if (!CanStartOperation) return;
        var items = GetSafeFiles();
        if (items.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("No hay liberaciones seguras ahora. Prueba Organizar carpeta (Ctrl+O) para ordenar sueltos."));
            return;
        }

        var preview = _impactService.Build(items.Select(i => i.Model), safeOnly: true, destinationResolver: _actionService.GetDestinationFor);
        var liberable = ClassificationService.FormatBytes(preview.BytesLiberable);
        var onlyMoves = preview.TrashCount == 0 && preview.MoveCount > 0;
        var window = new PreviewWindow(
            preview,
            onlyMoves
                ? (preview.MoveCount == 1 ? "Organizar 1 seguro" : $"Organizar {preview.MoveCount} seguros")
                : preview.BytesLiberable > 0
                    ? $"Revisar papelera · {liberable} lógicos"
                    : "Revisar limpieza",
            onlyMoves
                ? "Organización segura · nada a la papelera · Ctrl+Z deshace · 100% local."
                : "Borrados → papelera de Windows · vista previa · Ctrl+Z deshace · 100% local.",
            dryRun: false)
        {
            Owner = Application.Current.MainWindow
        };

        if (window.ShowDialog() != true || !window.Confirmed)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage(onlyMoves ? "Organización segura cancelada · nada se ha tocado · prueba Organizar (Ctrl+O)." : "Liberación cancelada · nada se ha modificado · 100% local."));
            return;
        }

        _ = RunActionsAsync(items, wasSafeBatch: true, successExtra: onlyMoves ? "Organización terminada · si quedan sueltos: Organizar (Ctrl+O)." : "Archivos enviados a papelera; su tamaño no equivale a espacio liberado.");
    }

    private bool CanApplySafe() => CanStartOperation && GetSafeFiles().Count > 0;

    [RelayCommand(CanExecute = nameof(CanApplySelected))]
    private void ApplySelected()
    {
        if (!CanStartOperation) return;
        var selected = GetFiles().Where(f => f.IsSelected && f.CanApply).ToList();
        if (selected.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Nada aplicable en la selección · marca archivos o usa Organizar (Ctrl+O)."));
            return;
        }

        var preview = _impactService.Build(selected.Select(i => i.Model), safeOnly: false, destinationResolver: _actionService.GetDestinationFor);
        var n = selected.Count;
        var onlyMoves = preview.TrashCount == 0 && preview.MoveCount > 0;
        var onlyTrash = preview.MoveCount == 0 && preview.TrashCount > 0;
        var title = onlyMoves
            ? (n == 1 ? "Organizar 1 seleccionado" : $"Organizar {n} seleccionados")
            : onlyTrash
                ? (n == 1 ? "Papelera: 1 seleccionado" : $"Papelera: {n} seleccionados")
                : (n == 1 ? "Aplicar 1 seleccionado" : $"Aplicar {n} seleccionados");
        var subtitle = onlyMoves
            ? "Solo se mueven a subcarpetas · nada a la papelera · Ctrl+Z deshace · 100% local."
            : onlyTrash
                ? "Irán a la papelera de Windows · Ctrl+Z deshace · 100% local · sin cuenta."
                : "Impacto de lo marcado · papelera y/o carpetas · Ctrl+Z deshace · 100% local.";
        var window = new PreviewWindow(preview, title, subtitle, dryRun: false)
        {
            Owner = Application.Current.MainWindow
        };

        if (window.ShowDialog() != true || !window.Confirmed)
        {
            WeakReferenceMessenger.Default.Send(new StatusMessage("Selección no aplicada · nada se ha tocado · cambia las marcas y reintenta."));
            return;
        }

        _ = RunActionsAsync(
            selected,
            wasSafeBatch: false,
            successExtra: onlyMoves
                ? "Selección organizada · «Ver resultado» o sigue en la lista · Ctrl+Z deshace."
                : "Selección aplicada · Ctrl+Z deshace · 100% local.");
    }

    private bool CanApplySelected() => CanStartOperation && GetFiles().Any(f => f.IsSelected && f.CanApply);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (!CanUndo() || Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
        IsExecuting = true;
        var expected = _actionService.LastUndoEntry;
        var restored = false;
        var status = "";
        try
        {
            WeakReferenceMessenger.Default.Send(new ActionStartedMessage("Deshaciendo el último cambio…", "Se comprueba que el archivo siga disponible y no haya cambiado"));
            var entry = _actionService.UndoLast();
            restored = entry is not null;
            status = entry is null ? "No hay más acciones que deshacer." : $"Deshecho · «{Path.GetFileName(entry.OriginalPath)}» vuelve a su sitio. Actualizando el análisis…";
            LastReport = new(1, restored ? 1 : 0, 0, 0, false, 0, 0, [], entry?.PersistenceWarning ?? "", "Deshacer");
        }
        catch (Exception ex)
        {
            var reason = FileActionErrors.Describe(ex);
            status = $"No se pudo deshacer. {reason}";
            LastReport = new(1, 0, 0, 1, false, 0, 0,
                [new(Path.GetFileName(expected?.OriginalPath ?? "Último archivo"), expected?.ResultPath ?? "", reason)], "", "Deshacer");
        }
        finally
        {
            IsExecuting = false;
            Volatile.Write(ref _running, 0);
            UpdateUndoState();
            WeakReferenceMessenger.Default.Send(new ActionCompletedMessage(false, restored ? 1 : 0, restored ? 0 : 1, [], status, "", false, !restored));
        }
        if (restored) WeakReferenceMessenger.Default.Send(new InventoryRefreshRequestedMessage());
    }

    private bool CanUndo() => CanStartOperation && _actionService.CanUndo;

    public void RefreshUndoState() => UpdateUndoState();

    private void UpdateUndoState()
    {
        UndoCount = _actionService.UndoCount;
        UndoBadgeText = UndoCount == 0 ? "sin pila" : UndoCount == 1 ? "1 deshacer" : $"{UndoCount} deshacer";
        UndoToolTip = UndoCount == 0
            ? "Nada que deshacer todavía · Ctrl+Z tras organizar o liberar"
            : UndoCount == 1
                ? "Ctrl+Z · deshace el último movimiento u organización"
                : $"Ctrl+Z · deshace la última de {UndoCount} acciones en pila";
        if (_actionService.LastUndoEntry is { } last)
            UndoToolTip += $"\n{Path.GetFileName(last.OriginalPath)} → {last.OriginalPath}";
        UndoCommand.NotifyCanExecuteChanged();
    }

}
