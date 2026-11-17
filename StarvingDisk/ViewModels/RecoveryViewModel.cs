using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public sealed class RecoveryRow(OperationJournalRecord record)
{
    public OperationJournalRecord Record { get; } = record;
    public string Name => Path.GetFileName(Record.SourcePath);
    public string OriginalPath => Record.SourcePath;
    public string CurrentPath => Record.Type == ActionType.DeletePermanently
        ? "Eliminación permanente" : Record.Result?.ResultPath ?? Record.PlannedPath;
    public string DateText => Record.UpdatedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public string StateText => Record.State switch
    {
        OperationJournalState.Completed => Record.Type switch
        {
            ActionType.Move => "Movimiento confirmado",
            ActionType.Trash => "Envío a papelera confirmado",
            _ => "Eliminación permanente confirmada"
        },
        OperationJournalState.Restored => "Restaurado según el registro",
        OperationJournalState.RestorePrepared when FileActionService.CanReviewRecordedResult(Record) => "Restauración interrumpida · revisar reintento",
        OperationJournalState.RestorePrepared => "Restauración sin resultado confirmado · revisión manual",
        OperationJournalState.Prepared or OperationJournalState.Failed when Record.Result?.Transfer is not null => "Copia verificada · traslado sin confirmar",
        OperationJournalState.Failed => "Operación con incidencias · revisión manual",
        _ => "Resultado sin confirmar · revisión manual"
    };
}

public partial class RecoveryViewModel : ObservableObject, IDisposable
{
    private readonly FileActionService _files;
    private readonly ActionViewModel _actions;
    private readonly IRecoveryReviewer _reviewer;
    private bool _disposed;
    private long _version;
    private OperationRecoveryPlan? _reviewed;
    public ObservableCollection<RecoveryRow> Records { get; } = [];
    [ObservableProperty] private RecoveryRow? _selected;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "Actualiza para consultar el diario local. No se ejecutará ninguna operación.";
    [ObservableProperty] private string _issuesText = "";
    [ObservableProperty] private string _reviewText = "Selecciona un registro y pulsa Revisar. Los registros incompletos requieren revisión manual de sus ubicaciones.";
    private bool HasListedSelection => Selected is not null && Records.Any(row => ReferenceEquals(row, Selected));
    public bool CanReview => !_disposed && !IsBusy && _actions.CanRecover && HasListedSelection;
    public bool CanConfirm => CanReview && _reviewed is { } plan && Selected!.Record.Id == plan.Id;
    public RecoveryViewModel(FileActionService files, ActionViewModel actions, IRecoveryReviewer? reviewer = null)
    { _files = files; _actions = actions; _reviewer = reviewer ?? files; _actions.PropertyChanged += ActionsChanged; }
    private void ActionsChanged(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(ActionViewModel.CanRecover)) NotifyCommands(); }
    private void NotifyCommands() { ReviewCommand.NotifyCanExecuteChanged(); ConfirmRestoreCommand.NotifyCanExecuteChanged(); }
    partial void OnIsBusyChanged(bool value) => NotifyCommands();
    partial void OnSelectedChanged(RecoveryRow? value)
    {
        _version++;
        _reviewed = null;
        ReviewText = value is null ? "Selecciona un registro para revisarlo." :
            $"{value.StateText}\nOrigen registrado: {value.OriginalPath}\nUbicación registrada: {value.CurrentPath}\n{value.Record.Error}";
        NotifyCommands();
    }
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_disposed || IsBusy) return;
        IsBusy = true;
        try
        {
            var id = Selected?.Record.Id;
            _reviewed = null;
            var version = ++_version;
            var listing = await Task.Run(_files.Journal.List);
            if (_disposed || version != _version) return;
            Records.Clear();
            foreach (var record in listing.Records) Records.Add(new(record));
            Selected = Records.FirstOrDefault(r => r.Record.Id == id);
            IssuesText = string.Join("\n", listing.Issues);
            Status = $"{Records.Count} registros mostrados · {(listing.IsPartial ? "consulta parcial; hay registros omitidos o no válidos" : "consulta completada")}. No se ha restaurado ningún archivo.";
        }
        finally { if (!_disposed) IsBusy = false; }
    }
    [RelayCommand(CanExecute = nameof(CanReview))]
    public async Task ReviewAsync()
    {
        if (!CanReview) return;
        var id = Selected!.Record.Id;
        var version = ++_version;
        var completed = FileActionService.CanReviewRecordedResult(Selected.Record);
        var interrupted = Selected.Record.State != OperationJournalState.Completed;
        _reviewed = null;
        if (completed && Selected.Record.Type == ActionType.DeletePermanently)
        {
            ReviewText = $"Eliminación permanente confirmada\nOrigen: {Selected.OriginalPath}\nEl archivo no admite restauración.";
            Status = "Recibo de eliminación permanente.";
            NotifyCommands();
            return;
        }
        IsBusy = true;
        try
        {
            if (!completed)
            {
                await ShowInspectionAsync();
                return;
            }
            OperationRecoveryPlan plan;
            try { plan = await Task.Run(() => _reviewer.ReviewRecovery(id)); }
            catch (Exception ex) when (interrupted && ex is (IOException or InvalidOperationException or UnauthorizedAccessException or Win32Exception))
            {
                await ShowInspectionAsync(FileActionErrors.Describe(ex));
                return;
            }
            if (_disposed || version != _version) return;
            _reviewed = plan;
            var method = plan.Transfer is null ? "Se restaurará al mismo volumen."
                : "Se comprobará la huella de la copia entre unidades antes de retirar el archivo de su ubicación actual.";
            ReviewText = $"Restauración propuesta\nDesde: {plan.CurrentPath}\nHasta: {plan.OriginalPath}\n{ClassificationService.FormatBytes(plan.SizeBytes)} lógicos · modificado {plan.ModifiedUtc.ToLocalTime():dd/MM/yyyy HH:mm}\n\nIdentidad y destino comprobados. No se sobrescriben archivos. {method}";
            Status = "Revisa ambas ubicaciones. Solo Confirmar restauración ejecutará el cambio.";
        }
        catch (Exception ex)
        {
            if (!_disposed && version == _version)
            { ReviewText = FileActionErrors.Describe(ex); Status = "No se pudo completar la revisión. El registro puede estar en uso; actualiza y vuelve a intentarlo. No se restauró ningún archivo."; }
        }
        finally { if (!_disposed) IsBusy = false; }

        async Task ShowInspectionAsync(string? retryError = null)
        {
            var inspection = await Task.Run(() => _reviewer.InspectRecovery(id));
            if (_disposed || version != _version) return;
            var details = retryError is null ? "" : $"Reintento no disponible. {retryError}\n\n";
            ReviewText = $"{details}Diagnóstico de ubicaciones · solo lectura\nObservado: {inspection.ObservedUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}\n\nOrigen: {inspection.Original.Path}\n{inspection.Original.Message}\n\n" +
                (inspection.Destination is { } destination ? $"Destino: {destination.Path}\n{destination.Message}\n\n" : "") + inspection.Summary;
            Status = "Diagnóstico terminado. No se ha restaurado ningún archivo ni cambiado el registro. Una nueva revisión vuelve a consultar sus ubicaciones.";
        }
    }
    [RelayCommand(CanExecute = nameof(CanConfirm))]
    public async Task ConfirmRestoreAsync()
    {
        if (!CanConfirm) return;
        var plan = _reviewed!;
        _reviewed = null;
        IsBusy = true;
        (bool Completed, string Message) outcome;
        try { outcome = await _actions.RecoverJournalAsync(plan); }
        finally { if (!_disposed) IsBusy = false; }
        if (_disposed) return;
        await RefreshAsync();
        Status = outcome.Message;
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _version++; _reviewed = null;
        _actions.PropertyChanged -= ActionsChanged;
        NotifyCommands();
    }
}
