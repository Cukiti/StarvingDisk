using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class ActionViewModel
{
    public bool CanRecover => CanStartOperation;
    public async Task<(bool Completed, string Message)> RecoverJournalAsync(OperationRecoveryPlan plan)
    {
        if (!CanStartOperation || Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return (false, "Ya hay un trabajo activo. Espera y vuelve a revisar el registro.");
        IsExecuting = true;
        var restored = false;
        var status = "";
        try
        {
            WeakReferenceMessenger.Default.Send(new ActionStartedMessage("Restaurando el archivo revisado…", "Confirmado por ti · se revalidan identidad, protecciones y destino"));
            var entry = await Task.Run(() => _actionService.RestoreReviewed(plan));
            restored = true;
            status = "Archivo restaurado en la ubicación revisada. " + entry.PersistenceWarning;
            LastReport = new(1, 1, 0, 0, false, 0, 0, [], entry.PersistenceWarning, "Recuperación revisada");
        }
        catch (Exception ex)
        {
            var reason = FileActionErrors.Describe(ex);
            status = "No se pudo confirmar la restauración. " + reason;
            LastReport = new(1, 0, 0, 1, false, 0, 0,
                [new(System.IO.Path.GetFileName(plan.OriginalPath), plan.CurrentPath, reason)], "", "Recuperación revisada");
        }
        finally
        {
            IsExecuting = false;
            Volatile.Write(ref _running, 0);
            UpdateUndoState();
            WeakReferenceMessenger.Default.Send(new ActionCompletedMessage(false, restored ? 1 : 0, restored ? 0 : 1,
                [], status, "", false, !restored || LastReport?.Warning.Length > 0));
        }
        if (restored) WeakReferenceMessenger.Default.Send(new InventoryRefreshRequestedMessage());
        return (restored, status);
    }
}
