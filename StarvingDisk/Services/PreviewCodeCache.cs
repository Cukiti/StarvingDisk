using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace StarvingDisk.Services;

// Process-local snapshots. Source and staged handles deny writes/deletion until retirement.
internal sealed class PreviewCodeCache : IDisposable
{
    internal static PreviewCodeCache Shared { get; } = CreateShared();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Snapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;
    private static PreviewCodeCache CreateShared()
    {
        var cache = new PreviewCodeCache();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { cache.Dispose(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { } };
        return cache;
    }
    internal async Task<Access> AcquireAsync(string executable, string sid, CancellationToken token)
    {
        executable = Path.GetFullPath(executable);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            long copiedBytes = 0;
            if (!_snapshots.TryGetValue(executable, out var snapshot))
            {
                if (_snapshots.Count >= 2) throw new IOException("Demasiadas distribuciones del trabajador en este proceso.");
                snapshot = await BuildAsync(executable, token).ConfigureAwait(false);
                copiedBytes = snapshot.BytesCopied;
                _snapshots.Add(executable, snapshot);
            }
            token.ThrowIfCancellationRequested();
            if (!snapshot.Grants.TryGetValue(sid, out var count)) SetAccess(snapshot.CodeDirectory, sid, true);
            snapshot.Grants[sid] = count + 1;
            snapshot.Users++;
            return new Access(this, snapshot, sid, copiedBytes);
        }
        finally { _gate.Release(); }
    }
    private static async Task<Snapshot> BuildAsync(string executable, CancellationToken token)
    {
        var lease = new PreviewContainerRecovery().Begin();
        var snapshot = new Snapshot(lease, Path.Combine(lease.DirectoryPath, "code"), Path.GetFileName(executable));
        try
        {
            Directory.CreateDirectory(snapshot.CodeDirectory);
            var source = Path.GetDirectoryName(executable)!;
            var basename = Path.GetFileNameWithoutExtension(executable);
            var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { Path.GetFileName(executable), basename + ".dll", basename + ".deps.json", basename + ".runtimeconfig.json" };
            FileStream OpenSource(string relative)
            {
                var full = Path.GetFullPath(Path.Combine(source, relative));
                if (!full.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("Ruta de código no válida.");
                // Reject links in all relative components, not only the final file.
                for (var path = full; path != source; path = Path.GetDirectoryName(path)!)
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Código con enlaces no admitido.");
                return new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
            }
            var depsName = basename + ".deps.json";
            var deps = OpenSource(depsName);
            snapshot.Handles.Add(deps);
            if (deps.Length > 4 * 1024 * 1024) throw new IOException("Inventario de código demasiado grande.");
            using (var document = await JsonDocument.ParseAsync(deps, cancellationToken: token).ConfigureAwait(false))
                foreach (var target in document.RootElement.GetProperty("targets").EnumerateObject())
                    foreach (var library in target.Value.EnumerateObject())
                        foreach (var kind in new[] { "runtime", "native", "resources", "runtimeTargets" })
                            if (library.Value.TryGetProperty(kind, out var assets))
                                foreach (var asset in assets.EnumerateObject())
                                {
                                    var relative = asset.Name.Replace('/', Path.DirectorySeparatorChar);
                                    var full = Path.GetFullPath(Path.Combine(source, relative));
                                    if (!full.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("Ruta de código no válida.");
                                    if (File.Exists(full)) selected.Add(relative);
                                    else if (File.Exists(Path.Combine(source, Path.GetFileName(relative)))) selected.Add(Path.GetFileName(relative));
                                }
            if (selected.Count > 1024) throw new IOException("Demasiados archivos de código.");
            long total = 0;
            foreach (var relative in selected)
            {
                token.ThrowIfCancellationRequested();
                var input = relative == depsName ? deps : OpenSource(relative);
                if (input != deps) snapshot.Handles.Add(input);
                if ((total += input.Length) > 512L * 1024 * 1024) throw new IOException("Código demasiado grande.");
                input.Position = 0;
                var destination = Path.GetFullPath(Path.Combine(snapshot.CodeDirectory, relative));
                if (!destination.StartsWith(snapshot.CodeDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("Destino de código no válido.");
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
                    await input.CopyToAsync(output, token).ConfigureAwait(false);
                var locked = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
                snapshot.Handles.Add(locked);
                input.Position = 0;
                var originalHash = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
                var copiedHash = await SHA256.HashDataAsync(locked, token).ConfigureAwait(false);
                if (!originalHash.AsSpan().SequenceEqual(copiedHash)) throw new IOException("La copia del código no coincide con su origen.");
                snapshot.BytesCopied += locked.Length;
            }
            return snapshot;
        }
        catch { snapshot.Dispose(); throw; }
    }
    private static void SetAccess(string directory, string sid, bool allow)
    {
        var info = new DirectoryInfo(directory);
        var acl = info.GetAccessControl();
        var rule = new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
        if (allow) acl.AddAccessRule(rule); else acl.RemoveAccessRuleSpecific(rule);
        info.SetAccessControl(acl);
    }
    private void Release(Snapshot snapshot, string sid)
    {
        _gate.Wait();
        try
        {
            var count = snapshot.Grants[sid];
            if (count == 1) { SetAccess(snapshot.CodeDirectory, sid, false); snapshot.Grants.Remove(sid); }
            else snapshot.Grants[sid] = count - 1;
        }
        finally { snapshot.Users--; _gate.Release(); }
    }
    public void Dispose()
    {
        _gate.Wait();
        try
        {
            // On abrupt shutdown with active workers, leave receipts for next-start recovery.
            if (_snapshots.Values.Any(s => s.Users != 0)) return;
            _disposed = true;
            foreach (var snapshot in _snapshots.Values) snapshot.Dispose();
            _snapshots.Clear();
        }
        finally { _gate.Release(); }
    }
    internal sealed class Snapshot(PreviewContainerRecovery.Lease lease, string directory, string fileName) : IDisposable
    {
        internal string CodeDirectory => directory;
        internal string Executable => Path.Combine(directory, fileName);
        internal List<FileStream> Handles { get; } = [];
        internal Dictionary<string, int> Grants { get; } = new(StringComparer.Ordinal);
        internal int Users;
        internal long BytesCopied;
        public void Dispose() { foreach (var handle in Handles) handle.Dispose(); lease.Dispose(); }
    }
    internal sealed class Access(PreviewCodeCache cache, Snapshot snapshot, string sid, long copiedBytes) : IDisposable
    {
        private bool _disposed;
        internal string Executable => snapshot.Executable;
        internal long SnapshotBytes => snapshot.BytesCopied;
        internal long CopiedBytes => copiedBytes;
        public void Dispose() { if (_disposed) return; _disposed = true; cache.Release(snapshot, sid); }
    }
}
