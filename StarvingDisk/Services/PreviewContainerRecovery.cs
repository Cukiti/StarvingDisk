using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace StarvingDisk.Services;

internal sealed record PreviewContainerOwner(int Version, string Marker, string Id, string ProfileName,
    string UserSid, int ProcessId, long ProcessStartUtcTicks);
internal sealed record PreviewContainerRecoveryItem(string Id, string Status);
internal sealed record PreviewContainerRecoveryCursor(int Version, string? After);
internal sealed record PreviewContainerRecoveryReport(int Recovered, int Busy, int Preserved, int Failed, bool Truncated,
    IReadOnlyList<PreviewContainerRecoveryItem> Items);

internal sealed class PreviewContainerRecovery
{
    internal const string Marker = "StarvingDisk.PreviewLease.v1", ProfilePrefix = "StarvingDisk.Preview.v2.";
    internal const string OwnerFile = "owner.json";
    internal const string CursorFile = "recovery-cursor.json";
    internal static readonly string DefaultRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StarvingDisk-AppContainers"));
    private static readonly Lazy<Task<PreviewContainerRecoveryReport>> StartupRecovery = new(() => Task.Run(() => new PreviewContainerRecovery().Recover()));
    internal static Task<PreviewContainerRecoveryReport> Startup => StartupRecovery.Value;
    private readonly Action<string> _deleteProfile;
    internal string Root { get; }
    internal PreviewContainerRecovery(string? root = null, Action<string>? deleteProfile = null)
    { Root = Path.GetFullPath(root ?? DefaultRoot); _deleteProfile = deleteProfile ?? PreviewAppContainer.DeleteOwnedProfile; }

    internal Lease Begin()
    {
        Directory.CreateDirectory(Root);
        EnsureNoReparse(Root);
        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(Root, id);
        var lockPath = Path.Combine(Root, id + ".lock");
        var stream = new FileStream(lockPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (Directory.Exists(directory)) throw new IOException("Ya existe el directorio del trabajador.");
            Directory.CreateDirectory(directory);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            using var identity = WindowsIdentity.GetCurrent();
            acl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(directory).SetAccessControl(acl);
            using var self = Process.GetCurrentProcess();
            var owner = new PreviewContainerOwner(1, Marker, id, ProfilePrefix + id, identity.User!.Value,
                Environment.ProcessId, self.StartTime.ToUniversalTime().Ticks);
            // Intent reaches disk before CreateAppContainerProfile is called, covering partial profile creation.
            AtomicJsonFile.Write(Path.Combine(directory, OwnerFile), owner, keepBackup: false, maxBytes: 4096);
            return new Lease(this, directory, lockPath, stream, owner);
        }
        catch
        {
            stream.Dispose();
            // No profile has been created yet. Never recursively remove an unmarked directory here.
            try { if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory); } catch (IOException) { }
            throw;
        }
    }

    internal PreviewContainerRecoveryReport Recover(int maxCandidates = 128)
    {
        if (maxCandidates is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(maxCandidates));
        var items = new List<PreviewContainerRecoveryItem>();
        int recovered = 0, busy = 0, preserved = 0, failed = 0;
        var truncated = false;
        try
        {
            if (!Directory.Exists(Root)) return new(0, 0, 0, 0, false, items);
            EnsureNoReparse(Root);
            var sweepPath = Path.Combine(Root, "recovery.lock");
            if (File.Exists(sweepPath)) EnsureNoReparse(sweepPath);
            FileStream sweep;
            try { sweep = new FileStream(sweepPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { return new(0, 1, 0, 0, false, [new("recovery", "sweep_busy")]); }
            using var sweepLease = sweep;
            var after = ReadCursor();
            var candidates = SelectPage(after, maxCandidates + 1);
            // If the cursor's tail vanished, start the next cycle immediately.
            if (candidates.Length == 0 && after is not null) candidates = SelectPage(null, maxCandidates + 1);
            truncated = candidates.Length > maxCandidates;
            foreach (var directory in candidates.Take(maxCandidates))
            {
                var id = Path.GetFileName(directory);
                if (!Guid.TryParseExact(id, "N", out _)) { preserved++; items.Add(new("unrecognized", "unknown_directory")); continue; }
                FileStream? claim = null;
                var removed = false;
                try
                {
                    EnsureNoReparse(directory);
                    var lockPath = Path.Combine(Root, id + ".lock");
                    if (File.Exists(lockPath)) EnsureNoReparse(lockPath);
                    try { claim = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                    catch (IOException) { busy++; items.Add(new(id, "busy")); continue; }
                    var owner = ReadOwner(directory);
                    if (owner is null) { preserved++; items.Add(new(id, "invalid_or_missing_record")); continue; }
                    if (!OwnerDefinitelyGone(owner)) { busy++; items.Add(new(id, "owner_alive_or_unknown")); continue; }
                    DeleteUnderLease(directory, owner);
                    recovered++; removed = true; items.Add(new(id, "recovered"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                { failed++; items.Add(new(id, "cleanup_failed_preserved")); }
                finally
                {
                    claim?.Dispose();
                    if (removed) TryRemoveLock(Path.Combine(Root, id + ".lock"));
                }
            }
            var cursorPath = Path.Combine(Root, CursorFile);
            if (File.Exists(cursorPath)) EnsureNoReparse(cursorPath);
            AtomicJsonFile.Write(cursorPath, new PreviewContainerRecoveryCursor(1,
                truncated ? Path.GetFileName(candidates[maxCandidates - 1]) : null), keepBackup: false, maxBytes: 4096);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { failed++; items.Add(new("root", "root_unavailable_or_unsafe")); }
        var report = new PreviewContainerRecoveryReport(recovered, busy, preserved, failed, truncated, items);
        try { EnsureNoReparse(Root); AtomicJsonFile.Write(Path.Combine(Root, "recovery-last.json"), report, keepBackup: false, maxBytes: 64 * 1024); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return report;
    }
    private string? ReadCursor()
    {
        var path = Path.Combine(Root, CursorFile);
        if (!File.Exists(path)) return null;
        EnsureNoReparse(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > 4096) return null;
        PreviewContainerRecoveryCursor? cursor;
        try { cursor = JsonSerializer.Deserialize<PreviewContainerRecoveryCursor>(stream); }
        catch (JsonException) { return null; }
        var after = cursor?.After;
        return cursor?.Version == 1 && after is { Length: > 0 and <= 255 } && after is not "." and not ".." &&
            after.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? after : null;
    }
    private string[] SelectPage(string? after, int limit)
    {
        // Enumerate names only, retaining at most one page plus lookahead in memory.
        // Ordering is explicit: filesystem enumeration order cannot serve as a durable cursor.
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in Directory.EnumerateDirectories(Root))
        {
            var name = Path.GetFileName(directory);
            if (after is not null && StringComparer.OrdinalIgnoreCase.Compare(name, after) <= 0) continue;
            names.Add(name);
            if (names.Count > limit) names.Remove(names.Max!);
        }
        return names.Select(name => Path.Combine(Root, name)).ToArray();
    }
    private PreviewContainerOwner? ReadOwner(string directory)
    {
        var path = Path.Combine(directory, OwnerFile);
        if (!File.Exists(path)) return null;
        EnsureNoReparse(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > 4096) return null;
        PreviewContainerOwner? owner;
        try { owner = JsonSerializer.Deserialize<PreviewContainerOwner>(stream); }
        catch (JsonException) { return null; }
        using var identity = WindowsIdentity.GetCurrent();
        var id = Path.GetFileName(directory);
        return owner is { Version: 1, ProcessId: > 0 } && owner.ProcessStartUtcTicks > DateTime.UnixEpoch.Ticks &&
            owner.ProcessStartUtcTicks <= DateTime.UtcNow.AddMinutes(5).Ticks &&
            owner.Marker == Marker && owner.Id == id && owner.ProfileName == ProfilePrefix + id && owner.UserSid == identity.User!.Value ? owner : null;
    }
    private static bool OwnerDefinitelyGone(PreviewContainerOwner owner)
    {
        try
        {
            using var process = Process.GetProcessById(owner.ProcessId);
            return process.HasExited || process.StartTime.ToUniversalTime().Ticks != owner.ProcessStartUtcTicks;
        }
        catch (ArgumentException) { return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException) { return false; }
    }
    private void DeleteUnderLease(string directory, PreviewContainerOwner owner)
    {
        var absolute = Path.GetFullPath(directory);
        if (!string.Equals(Path.GetDirectoryName(absolute), Root, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(absolute) != owner.Id || owner.ProfileName != ProfilePrefix + owner.Id || ReadOwner(absolute) != owner)
            throw new IOException("El registro de recuperación no corresponde a su directorio.");
        // Bound inspection before either deletion. Preserve links and unexpected oversized trees for review.
        EnsureNoReparse(Root);
        var pending = new Stack<(string Directory, int Depth)>(); pending.Push((absolute, 0));
        int entries = 0; long bytes = 0;
        while (pending.TryPop(out var current))
        {
            EnsureNoReparse(current.Directory);
            if (current.Depth > 16) throw new IOException("Árbol temporal demasiado profundo.");
            foreach (var entry in new DirectoryInfo(current.Directory).EnumerateFileSystemInfos())
            {
                if (++entries > 4096 || (entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Árbol temporal con enlaces o demasiadas entradas.");
                if (entry is DirectoryInfo child) pending.Push((child.FullName, current.Depth + 1));
                else if (entry is FileInfo file && (bytes += file.Length) > 513L * 1024 * 1024) throw new IOException("Árbol temporal demasiado grande.");
            }
        }
        _deleteProfile(owner.ProfileName); // Failure preserves the durable receipt and code for a later retry.
        EnsureNoReparse(absolute);
        if (ReadOwner(absolute) != owner) throw new IOException("El registro cambió durante la retirada del perfil.");
        // Remove the receipt last: interrupted file deletion must remain recoverable.
        foreach (var entry in Directory.EnumerateFileSystemEntries(absolute))
        {
            if (Path.GetFileName(entry) == OwnerFile) continue;
            EnsureNoReparse(entry);
            if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true); else File.Delete(entry);
        }
        File.Delete(Path.Combine(absolute, OwnerFile));
        Directory.Delete(absolute);
    }
    private static void EnsureNoReparse(string path)
    { if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("La recuperación no sigue enlaces."); }
    private static void TryRemoveLock(string path)
    { try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    internal sealed class Lease(PreviewContainerRecovery store, string directory, string lockPath, FileStream stream, PreviewContainerOwner owner) : IDisposable
    {
        private bool _disposed;
        internal string DirectoryPath => directory;
        internal string ProfileName => owner.ProfileName;
        internal PreviewContainerOwner Owner => owner;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { store.DeleteUnderLease(directory, owner); }
            finally { stream.Dispose(); if (!Directory.Exists(directory)) TryRemoveLock(lockPath); }
        }
    }
}
