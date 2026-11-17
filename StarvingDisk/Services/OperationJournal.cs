using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public interface IOperationJournalWriter
{
    void Write(string path, OperationJournalRecord record);
}
public sealed class AtomicOperationJournalWriter : IOperationJournalWriter
{
    public void Write(string path, OperationJournalRecord record) =>
        AtomicJsonFile.Write(path, record, new JsonSerializerOptions { WriteIndented = true }, maxBytes: OperationJournal.MaxRecordBytes);
}

/// <summary>One atomic intent/result record per file. Listing never resumes an operation.</summary>
public sealed class OperationJournal
{
    public const int MaxRecordBytes = 256 * 1024;
    private readonly string _directory;
    private readonly IOperationJournalWriter _writer;
    public Guid SessionId { get; } = Guid.NewGuid();
    public OperationJournal(string directory, IOperationJournalWriter? writer = null)
    { _directory = Path.GetFullPath(directory); _writer = writer ?? new AtomicOperationJournalWriter(); }

    private string RecordPath(Guid id) => Path.Combine(_directory, id.ToString("N") + ".json");
    public IDisposable AcquireLease(Guid id) => AtomicJsonFile.AcquireLock(RecordPath(id) + ".lock");
    public OperationJournalRecord Prepare(ActionType type, string source, string destination, OperationFileSnapshot snapshot)
    {
        var record = new OperationJournalRecord { Id = Guid.NewGuid(), SessionId = SessionId, Type = type,
            SourcePath = Path.GetFullPath(source), PlannedPath = destination, Initial = snapshot, State = OperationJournalState.Prepared };
        using var lease = AcquireLease(record.Id);
        Save(record);
        return record;
    }
    public OperationJournalRecord Read(Guid id)
    {
        var path = RecordPath(id);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("El registro no puede ser un enlace.");
        if (new FileInfo(path).Length > MaxRecordBytes) throw new InvalidDataException("Registro demasiado grande.");
        var record = JsonSerializer.Deserialize<OperationJournalRecord>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Registro vacío.");
        Validate(record, id);
        return record;
    }
    public void Complete(Guid id, ActionLogEntry entry)
    {
        using var lease = AcquireLease(id);
        CompleteUnderLease(id, entry);
    }
    internal void CompleteUnderLease(Guid id, ActionLogEntry entry)
    {
        var record = Read(id);
        if (record.State != OperationJournalState.Prepared) throw new InvalidDataException("El registro ya fue procesado.");
        Save(record with { Result = entry, State = OperationJournalState.Completed,
            Revision = record.Revision + 1, UpdatedUtc = DateTime.UtcNow });
    }

    internal void RecordVerifiedCopyUnderLease(Guid id, ActionLogEntry entry)
    {
        var record = Read(id);
        if (record.State != OperationJournalState.Prepared || record.Result is not null || entry.Transfer is null)
            throw new InvalidOperationException("El diario ya no corresponde a una copia pendiente.");
        Save(record with { Result = entry, Revision = record.Revision + 1, UpdatedUtc = DateTime.UtcNow });
    }
    public void Fail(Guid id, string error)
    {
        using var lease = AcquireLease(id);
        FailUnderLease(id, error);
    }
    internal void FailUnderLease(Guid id, string error)
    {
        var record = Read(id);
        Save(record with { State = OperationJournalState.Failed, Error = error[..Math.Min(error.Length, 2000)],
            Revision = record.Revision + 1, UpdatedUtc = DateTime.UtcNow });
    }
    // Caller holds the lease for the entire validation/restoration/commit sequence.
    public OperationJournalRecord ChangeStateUnderLease(OperationJournalRecord record,
        OperationJournalState state, string? restoredPath = null)
    {
        var next = record with { State = state, RestoredPath = restoredPath,
            Error = state == OperationJournalState.Restored ? "" : record.Error,
            Revision = record.Revision + 1, UpdatedUtc = DateTime.UtcNow };
        Save(next);
        return next;
    }
    private void Save(OperationJournalRecord record)
    {
        Validate(record, record.Id);
        _writer.Write(RecordPath(record.Id), record);
    }
    public OperationJournalListing List()
    {
        var records = new List<OperationJournalRecord>();
        var issues = new List<string>();
        var partial = false;
        try
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(_directory); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return new([], [], false); }
            if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
                return new([], ["La ubicación del diario no es una carpeta local verificable."], true);
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
            {
                if (++count > 5000) { partial = true; break; }
                try
                {
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id))
                        throw new InvalidDataException("Nombre de registro no válido.");
                    records.Add(Read(id));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
                { partial = true; if (issues.Count < 20) issues.Add($"{Path.GetFileName(path)}: registro no legible o no válido; se conserva para revisión."); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { partial = true; issues.Add("No se pudo consultar el diario. No se ha modificado ningún archivo."); }
        var ordered = records.OrderByDescending(r => r.UpdatedUtc).Take(200).ToArray();
        return new(ordered, issues, partial || records.Count > ordered.Length);
    }
    private static bool IsLocal(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
                !path.StartsWith(@"\\", StringComparison.Ordinal) && path.IndexOf(':', 2) < 0 &&
                string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }
    private static void Validate(OperationJournalRecord record, Guid expectedId)
    {
        if (record.SchemaVersion != 1 || record.Id != expectedId || record.Id == Guid.Empty || record.SessionId == Guid.Empty ||
            record.Revision < 0 || !Enum.IsDefined(record.State) || !Enum.IsDefined(record.Type) ||
            !IsLocal(record.SourcePath) || record.Initial is null || record.Initial.SizeBytes < 0 ||
            (record.RestoredPath is { } restored && (!IsLocal(restored) ||
                !string.Equals(Path.GetDirectoryName(restored), Path.GetDirectoryName(record.SourcePath), StringComparison.OrdinalIgnoreCase))) ||
            !(record.Type switch
            {
                ActionType.Move => IsLocal(record.PlannedPath),
                ActionType.Trash => record.PlannedPath == FileActionService.WindowsRecycleBinMarker,
                ActionType.DeletePermanently => record.PlannedPath == FileActionService.PermanentDeletionMarker &&
                    record.State is not (OperationJournalState.RestorePrepared or OperationJournalState.Restored) && record.RestoredPath is null,
                _ => false
            }))
            throw new InvalidDataException("El registro de operación no es válido.");
        if (record.Result is { } result)
        {
            if (result.Transfer is { } transfer &&
                (record.Type != ActionType.Move || string.IsNullOrWhiteSpace(transfer.SourceVolume) ||
                 string.IsNullOrWhiteSpace(transfer.DestinationVolume) || transfer.SourceVolume.Equals(transfer.DestinationVolume, StringComparison.OrdinalIgnoreCase) ||
                 transfer.Fingerprint is not { Length: 64 } || !transfer.Fingerprint.All(Uri.IsHexDigit) || result.ResultIdentity is null))
                throw new InvalidDataException("El recibo de copia verificada no es válido.");
            var validResultPath = record.Type == ActionType.DeletePermanently
                ? result.ResultPath == FileActionService.PermanentDeletionMarker &&
                    record.Initial.Identity is not null && result.ResultIdentity == record.Initial.Identity
                : IsLocal(result.ResultPath);
            if (result.JournalId != record.Id || result.Type != record.Type || !validResultPath ||
                result.PersistenceWarning is null ||
                !string.Equals(result.OriginalPath, record.SourcePath, StringComparison.OrdinalIgnoreCase) ||
                result.ResultSizeBytes != record.Initial.SizeBytes || result.ResultModifiedUtc is null ||
                (result.Transfer is null && result.ResultModifiedUtc != record.Initial.ModifiedUtc) ||
                (record.Type == ActionType.Move && !string.Equals(result.ResultPath, record.PlannedPath, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("El recibo no coincide con la intención guardada.");
            if (record.Type == ActionType.Trash)
            {
                var root = result.RecycleVolumeRoot ?? Path.GetPathRoot(record.SourcePath)!;
                var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
                if (!IsLocal(root) || !record.SourcePath.StartsWith(rootPrefix,
                        StringComparison.OrdinalIgnoreCase) ||
                    !result.ResultPath.StartsWith(Path.Combine(root, "$Recycle.Bin") + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("El recibo no pertenece a la papelera del origen.");
            }
            if (result.Transfer is null && record.Initial.Identity is { } initialIdentity && result.ResultIdentity is { } resultIdentity &&
                initialIdentity.Volume == resultIdentity.Volume && initialIdentity != resultIdentity)
                throw new InvalidDataException("La identidad cambió durante la operación.");
        }
        if ((record.State is OperationJournalState.Completed or OperationJournalState.RestorePrepared or OperationJournalState.Restored) && record.Result is null)
            throw new InvalidDataException("Falta el resultado confirmado de la operación.");
    }
}
