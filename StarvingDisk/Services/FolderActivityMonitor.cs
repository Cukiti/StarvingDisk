using System.IO;

namespace StarvingDisk.Services;

public readonly record struct ActivityCheckpoint(Guid Session, long Sequence);
public readonly record struct FolderActivityState(bool Running, bool HasActivity, bool Failed);

/// <summary>One session-scoped notification source. Never enumerates or opens file contents.</summary>
public sealed class FolderActivityMonitor : IDisposable
{
    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private Guid _session;
    private long _sequence, _acknowledged;
    private bool _failed, _disposed;

    public void Start(string path, bool recursive)
    {
        Stop();
        var reason = new ProtectionService().GetPathProtectionReason(path);
        if (reason is not null) throw new IOException(reason);
        var root = Path.GetFullPath(path);
        if (string.Equals(root, Path.GetPathRoot(root), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Elige una carpeta concreta para vigilar; no un volumen completo.");
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = recursive,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 8192
        };
        lock (_gate)
        {
            if (_disposed) { watcher.Dispose(); throw new ObjectDisposedException(nameof(FolderActivityMonitor)); }
            _session = Guid.NewGuid();
            var session = _session;
            _sequence = _acknowledged = 0;
            _failed = false;
            // Windows can report a direct child's directory timestamp when a deeper file changes.
            // Directory creation, removal and renaming have their own notifications.
            watcher.Changed += (_, e) => { if (!Directory.Exists(e.FullPath)) Signal(session, false); };
            watcher.Created += (_, _) => Signal(session, false);
            watcher.Deleted += (_, _) => Signal(session, false);
            watcher.Renamed += (_, _) => Signal(session, false);
            watcher.Error += (_, _) => Signal(session, true);
            _watcher = watcher;
            try { watcher.EnableRaisingEvents = true; }
            catch { _watcher = null; _session = Guid.Empty; watcher.Dispose(); throw; }
        }
    }

    // The session prevents delayed notifications and acknowledgements from affecting another folder.
    internal void Signal(Guid session, bool failed)
    {
        lock (_gate)
        {
            if (_watcher is null || session != _session || _failed) return;
            _sequence = Math.Min(_sequence + 1, long.MaxValue - 1);
            _failed |= failed;
        }
    }

    public ActivityCheckpoint Checkpoint()
    {
        lock (_gate) return new(_session, _sequence);
    }

    public void Acknowledge(ActivityCheckpoint checkpoint)
    {
        lock (_gate)
            if (_watcher is not null && checkpoint.Session == _session)
                _acknowledged = Math.Max(_acknowledged, Math.Min(checkpoint.Sequence, _sequence));
    }

    public FolderActivityState State
    {
        get { lock (_gate) return new(_watcher is not null && !_failed, _sequence > _acknowledged, _failed); }
    }

    public void Stop()
    {
        FileSystemWatcher? watcher;
        lock (_gate)
        {
            watcher = _watcher;
            _watcher = null;
            _session = Guid.Empty;
            _sequence = _acknowledged = 0;
            _failed = false;
        }
        watcher?.Dispose();
    }

    public void Dispose() { lock (_gate) _disposed = true; Stop(); }
}
