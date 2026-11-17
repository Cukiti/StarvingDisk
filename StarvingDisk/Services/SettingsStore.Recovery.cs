using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class SettingsBackupReview
{
    internal SettingsBackupReview(string path, byte[] backup, byte[]? primary, AppSettings settings)
    {
        SettingsPath = path;
        BackupSha256 = Convert.ToHexString(SHA256.HashData(backup));
        PrimarySha256 = primary is null ? null : Convert.ToHexString(SHA256.HashData(primary));
        BackupJson = Encoding.UTF8.GetString(backup);
        BackupBytes = backup.Length;
        Summary = $"Respaldo: {backup.Length:N0} bytes · protección reciente: {settings.ProtectRecentDays} días · " +
            $"{settings.WhitelistPatterns.Count} patrones de protección · {settings.Rules.Count} reglas. " +
            $"Inicio con Windows: {(settings.StartWithWindows ? "activado" : "desactivado")}; " +
            $"menú del Explorador: {(settings.ExplorerContextMenuEnabled ? "activado" : "desactivado")}; " +
            $"sondeo: {(settings.BackgroundProbeEnabled ? "activado" : "desactivado")}. " +
            (primary is null ? "Falta el archivo principal." : "El principal es ilegible y se conservará con otro nombre.");
    }
    public string SettingsPath { get; }
    public string BackupPath => SettingsPath + ".bak";
    public string BackupSha256 { get; }
    public string? PrimarySha256 { get; }
    public int BackupBytes { get; }
    public string BackupJson { get; }
    public string Summary { get; }
}

public sealed record SettingsRecoveryResult(string? PreservedPrimaryPath);

public sealed partial class SettingsStore
{
    private bool _recoveryRequiresRestart;
    public bool RecoveryRequiresRestart { get => Volatile.Read(ref _recoveryRequiresRestart); private set => Volatile.Write(ref _recoveryRequiresRestart, value); }

    private void EnsureRecoveryRestartNotRequired()
    {
        if (RecoveryRequiresRestart)
            throw new InvalidDataException("Reinicia StarvingDisk antes de guardar ajustes después de una recuperación.");
    }

    public SettingsBackupReview ReviewBackup()
    {
        EnsureRecoveryRestartNotRequired();
        ValidateRecoveryLocation();
        using var held = AcquireWriteLock();
        EnsureRecoveryRestartNotRequired();
        var primary = ReadRecoveryFile(_filePath, allowMissing: true);
        EnsurePrimaryNeedsRecovery(primary);
        var backup = ReadRecoveryFile(_filePath + ".bak", allowMissing: false)!;
        var settings = ParseRecoveryBackup(backup);
        return new(_filePath, backup, primary, settings);
    }

    public SettingsRecoveryResult RestoreReviewedBackup(SettingsBackupReview review)
    {
        EnsureRecoveryRestartNotRequired();
        if (!string.Equals(review.SettingsPath, _filePath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("La revisión pertenece a otro archivo de ajustes.");
        ValidateRecoveryLocation();
        using var held = AcquireWriteLock();
        EnsureRecoveryRestartNotRequired();
        // Hold the backup against writes/deletion until commit; never rotate it into the damaged primary.
        using var backupInput = OpenRecoveryFile(_filePath + ".bak");
        var backup = ReadRecoveryBytes(backupInput);
        if (Convert.ToHexString(SHA256.HashData(backup)) != review.BackupSha256)
            throw new InvalidDataException("El respaldo cambió. Revisa de nuevo antes de restaurar.");
        ParseRecoveryBackup(backup);
        var primary = ReadRecoveryFile(_filePath, allowMissing: true);
        if ((primary is null ? null : Convert.ToHexString(SHA256.HashData(primary))) != review.PrimarySha256)
            throw new InvalidDataException("El archivo principal cambió. Revisa de nuevo antes de restaurar.");
        EnsurePrimaryNeedsRecovery(primary);
        var temporary = _filePath + ".recovery-" + Guid.NewGuid().ToString("N") + ".tmp";
        var archive = primary is null ? null : _filePath + ".unreadable-" + Guid.NewGuid().ToString("N") + ".json";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            { output.Write(backup); output.Flush(flushToDisk: true); }
            ValidateRecoveryLocation();
            // The same cooperative lock is used by ordinary SettingsStore writers.
            var latest = ReadRecoveryFile(_filePath, allowMissing: true);
            if ((latest is null ? null : Convert.ToHexString(SHA256.HashData(latest))) != review.PrimarySha256)
                throw new InvalidDataException("El principal cambió durante la preparación. Revisa de nuevo.");
            // Once replacement is attempted, this instance may no longer save or authorize file operations.
            RecoveryRequiresRestart = true;
            if (archive is not null) File.Replace(temporary, _filePath, archive);
            else File.Move(temporary, _filePath); // Do not overwrite a concurrent first creation.
            ReadError = null;
            return new(archive);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Preserve an owned leftover if cleanup is unavailable. */ }
        }
    }

    private void ValidateRecoveryLocation()
    {
        if (_filePath.StartsWith(@"\\", StringComparison.Ordinal) || _filePath.IndexOf(':', 2) >= 0)
            throw new InvalidDataException("La recuperación requiere una ruta local sin dispositivos ni flujos alternativos.");
        for (var directory = Path.GetDirectoryName(_filePath); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("No se recuperan ajustes a través de enlaces de carpetas.");
            }
            catch (DirectoryNotFoundException) { }
            catch (FileNotFoundException) { }
        }
        RejectLink(_filePath); RejectLink(_filePath + ".bak"); RejectLink(_filePath + ".lock");
    }

    private static FileStream OpenRecoveryFile(string path)
    {
        RejectLink(path);
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (new FileStorageInfoReader().Read(path, input.Length).LinkCount is > 1)
                throw new InvalidDataException("No se recuperan ajustes enlazados físicamente a otro archivo.");
            return input;
        }
        catch { input.Dispose(); throw; }
    }

    private static byte[]? ReadRecoveryFile(string path, bool allowMissing)
    {
        try { using var input = OpenRecoveryFile(path); return ReadRecoveryBytes(input); }
        catch (FileNotFoundException) when (allowMissing) { return null; }
    }

    private static byte[] ReadRecoveryBytes(FileStream input)
    {
        if (input.Length > MaxBytes) throw new InvalidDataException("El archivo supera 1 MiB. Se conserva para revisión manual.");
        var bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        return bytes;
    }

    private static void EnsurePrimaryNeedsRecovery(byte[]? primary)
    {
        if (primary is null) return;
        try { using var stream = new MemoryStream(primary); var settings = JsonSerializer.Deserialize<AppSettings>(stream, JsonOptions); Validate(settings); }
        catch (Exception error) when (error is JsonException or InvalidDataException) { return; }
        throw new InvalidDataException("Los ajustes principales son legibles. No se reemplazan mediante recuperación.");
    }

    private static AppSettings ParseRecoveryBackup(byte[] backup)
    {
        var jsonBytes = backup.AsMemory();
        if (backup.Length >= 3 && backup[0] == 0xEF && backup[1] == 0xBB && backup[2] == 0xBF) jsonBytes = jsonBytes[3..];
        using var document = JsonDocument.Parse(jsonBytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("protectRecentDays", out _) ||
            !document.RootElement.TryGetProperty("whitelistPatterns", out _) ||
            !document.RootElement.TryGetProperty("rules", out _))
            throw new InvalidDataException("El respaldo no contiene las protecciones y reglas necesarias para recuperarlo.");
        using var stream = new MemoryStream(backup);
        var settings = JsonSerializer.Deserialize<AppSettings>(stream, JsonOptions);
        Validate(settings);
        if (!Enum.IsDefined(settings!.Theme) || settings.BackgroundProbeIntervalHours is < 1 or > 168 ||
            settings.Rules.Any(rule => !Enum.IsDefined(rule.Action) || (rule.Category is { } category && !Enum.IsDefined(category)) ||
                rule.MinAgeDays is < 0 || rule.MinSizeBytes is < 0))
            throw new InvalidDataException("El respaldo contiene opciones o reglas fuera de límites.");
        return settings;
    }
}
