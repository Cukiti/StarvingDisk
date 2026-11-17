using System.ComponentModel;
using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class FileActionService : IRecoveryReviewer
{
    /// <summary>Observe only the registered paths. Never infer a receipt, replay, or search the recycle bin.</summary>
    public OperationRecoveryInspection InspectRecovery(Guid id)
    {
        using var lease = Journal.AcquireLease(id);
        var record = Journal.Read(id);
        if (record.State is not (OperationJournalState.Prepared or OperationJournalState.Failed or OperationJournalState.RestorePrepared))
            throw new InvalidOperationException("Este registro requiere el flujo de revisión de su resultado confirmado.");
        var restoring = record.State == OperationJournalState.RestorePrepared;
        var entry = record.Result;
        // A cross-volume restore creates a new file ID. The outgoing transfer receipt identifies only the copy in PlannedPath.
        var originalIdentity = record.Initial.Identity;
        if (restoring) originalIdentity = entry?.Transfer is null ? entry?.ResultIdentity : null;
        var original = Observe(restoring ? record.RestoredPath ?? record.SourcePath : record.SourcePath, originalIdentity,
            record.Initial.SizeBytes, restoring && entry?.Transfer is null ? entry?.ResultModifiedUtc : record.Initial.ModifiedUtc,
            entry?.Transfer?.SourceVolume);
        var destinationPath = record.Type == ActionType.Move ? record.PlannedPath : null;
        // An incomplete trash intent has no authoritative recycle-bin path. Do not guess one.
        var destination = destinationPath is null ? null : Observe(destinationPath, entry?.ResultIdentity ?? record.Initial.Identity,
            entry?.ResultSizeBytes ?? record.Initial.SizeBytes, entry?.ResultModifiedUtc ?? record.Initial.ModifiedUtc,
            entry?.Transfer?.DestinationVolume);
        var summary = record.Type == ActionType.DeletePermanently
            ? "Se revisa únicamente la ubicación de origen. Su ausencia no basta para confirmar la eliminación permanente."
            : destination is null
            ? "Este diagnóstico no inspecciona la Papelera. La ausencia del origen no confirma un envío ni una restauración. Revisa la Papelera y el recibo manualmente; no se busca por nombre."
            : original.State == RecoveryLocationState.Compatible && destination.State == RecoveryLocationState.Missing
                ? "Se observa un archivo compatible en el origen y no se encuentra la ubicación de destino. Esto no confirma si la operación no empezó o si ya se deshizo."
            : original.State == RecoveryLocationState.Missing && destination.State == RecoveryLocationState.Compatible
                ? "Se observa un archivo compatible en el destino y no se encuentra el origen. Esto no completa el recibo ni autoriza a restaurarlo."
            : original.State == RecoveryLocationState.Missing && destination.State == RecoveryLocationState.Missing
                ? "No se encuentra ninguna de las dos ubicaciones registradas. No se infiere eliminación ni se buscan otras rutas."
            : "Las ubicaciones no permiten establecer un resultado único. Puede haber conflictos, cambios o datos que no se pudieron verificar.";
        return new(record.Id, record.Revision, record.State, DateTime.UtcNow, original, destination,
            summary + " Diagnóstico de metadatos de este momento; no verifica contenido. El registro se conserva sin cambios.");
    }

    private RecoveryLocationObservation Observe(string path, FileIdentity? identity, long? size, DateTime? modified, string? expectedVolume)
    {
        var reason = _protection.GetPathProtectionReason(path);
        if (reason is not null)
            return new(path, RecoveryLocationState.Unavailable, "Ruta excluida por protección; no se ha inspeccionado.");
        if (expectedVolume is not null)
        {
            try
            {
                if (!SameVolume(expectedVolume, _volumeIdentity(path)))
                    return new(path, RecoveryLocationState.Unavailable, "Esta ruta apunta a una unidad distinta de la registrada.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
            { return new(path, RecoveryLocationState.Unavailable, "No se pudo verificar la unidad registrada. Comprueba la conexión y vuelve a revisar."); }
        }
        try
        {
            var attributes = File.GetAttributes(path); // Missing is distinct from denied access.
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Offline)) != 0)
                return new(path, RecoveryLocationState.Unavailable, "Enlace, carpeta o archivo sin disponibilidad local; no se inspecciona.");
            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var info = new FileInfo(path);
            var storage = new FileStorageInfoReader().Read(path, info.Length);
            if (identity is null || size is null || modified is null || storage.Identity is null || storage.LinkCount != 1)
                return new(path, RecoveryLocationState.Unverifiable, "Archivo presente, pero faltan identidad o metadatos suficientes, o existen enlaces físicos.");
            return storage.Identity == identity && info.Length == size && info.LastWriteTimeUtc == modified
                ? new(path, RecoveryLocationState.Compatible, "Identidad, tamaño y fecha compatibles con el registro. No se ha comparado el contenido.")
                : new(path, RecoveryLocationState.Changed, "Archivo presente con identidad, tamaño o fecha distintos; no se acepta como el archivo registrado.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        { return new(path, RecoveryLocationState.Missing, "No se encuentra esta ubicación registrada."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return new(path, RecoveryLocationState.Unavailable, "No se pudo verificar esta ubicación por bloqueo, acceso o error de lectura. No se considera ausente."); }
    }
}
