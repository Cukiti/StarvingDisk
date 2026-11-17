using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

internal static class VerifiedVolumeTransfer
{
    private const string DefaultStream = "::$DATA";
    private const int ErrorHandleEof = 38;
    private const int ErrorInvalidParameter = 87;

    public static void Move(FileItem reviewed, string destination, string? expectedFingerprint, Action verifyPolicy,
        Action<string, FileIdentity, DateTime>? persistCopy, OperationFileSnapshot? restoreMetadata)
    {
        var source = reviewed.FullPath;
        if (reviewed.StorageInfo?.Identity is null && reviewed.StorageInfo?.PathIdentity is null)
            throw new IOException("No se pudo verificar la identidad del archivo de origen.");
        if ((File.GetAttributes(source) & FileAttributes.ReadOnly) != 0)
            throw new IOException("El archivo tiene el atributo de solo lectura.");

        var fingerprint = WithStreams(source, FileShare.Read, FileAccess.Read, streams =>
        {
            verifyPolicy();
            var current = FileStorageInfoReader.Read(streams[0].Handle.SafeFileHandle, reviewed.SizeBytes);
            if ((current.Identity ?? current.PathIdentity) != (reviewed.StorageInfo?.Identity ?? reviewed.StorageInfo?.PathIdentity) ||
                current.LinkCount != 1)
                throw new IOException("La identidad del archivo de origen cambió antes de copiarlo.");
            var before = Fingerprint(streams);
            if (expectedFingerprint is not null && !string.Equals(before, expectedFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new IOException("El contenido ya no coincide con el recibo de la copia verificada.");
            File.Copy(source, destination, overwrite: false);
            return before;
        });

        new ProtectionService().EnsurePathAllowed(destination);
        WithStreams(destination, FileShare.Read, FileAccess.ReadWrite, streams =>
        {
            if (Fingerprint(streams) != fingerprint)
                throw new IOException("La copia no coincide con el original. Se conservan las dos rutas para revisión.");

            var handle = streams[0].Handle.SafeFileHandle;
            if (restoreMetadata is { } metadata)
            {
                File.SetCreationTimeUtc(handle, metadata.CreatedUtc);
                File.SetLastWriteTimeUtc(handle, metadata.ModifiedUtc);
                if (File.GetCreationTimeUtc(handle) != metadata.CreatedUtc ||
                    File.GetLastWriteTimeUtc(handle) != metadata.ModifiedUtc)
                    throw new IOException("No se pudieron restaurar las fechas originales. Se conservan las dos copias.");
            }
            foreach (var stream in streams) stream.Handle.Flush(flushToDisk: true);

            var storage = new FileStorageInfoReader().Read(destination, reviewed.SizeBytes);
            if ((storage.Identity ?? storage.PathIdentity) is not { } identity || storage.LinkCount != 1)
                throw new IOException("No se pudo verificar la identidad de la copia. Se conserva el original.");
            persistCopy?.Invoke(fingerprint, identity, File.GetLastWriteTimeUtc(handle));

            // Open and remove that exact file only after the destination has been flushed and verified.
            LocalFileDeletion.Delete(reviewed, () =>
            {
                verifyPolicy();
                var current = WithStreams(source, FileShare.Read | FileShare.Delete, FileAccess.Read, Fingerprint);
                if (current != fingerprint)
                    throw new IOException("El original cambió durante la copia. Se conservan las dos rutas para revisión.");
            });
            return true;
        });
    }

    public static string ReadFingerprint(string path) =>
        WithStreams(path, FileShare.Read, FileAccess.Read, Fingerprint);

    internal static T WithMatchingDuplicate<T>(FileItem candidate, RetainedDuplicate retained, Func<T> apply)
    {
        var retainedPath = LocalVolumeAliases.Resolve(retained.Path);
        var protection = new ProtectionService();
        protection.EnsurePathAllowed(retainedPath);
        if (!File.Exists(retainedPath))
            throw new IOException("La copia que se iba a conservar ya no está disponible. Vuelve a revisar el grupo.");
        if (StringComparer.OrdinalIgnoreCase.Equals(candidate.FullPath, retainedPath) ||
            (candidate.StorageInfo?.Identity ?? candidate.StorageInfo?.PathIdentity) is not { } candidateIdentity ||
            candidateIdentity == retained.Identity)
            throw new IOException("No se pudo verificar una segunda copia independiente.");

        return WithStreams(retainedPath, FileShare.Read, FileAccess.Read, kept =>
        {
            EnsureReviewedCopy(retainedPath, kept[0].Handle, retained.Identity, retained.SizeBytes, retained.CreatedUtc, retained.ModifiedUtc);
            var expected = Fingerprint(kept);
            var actual = WithStreams(candidate.FullPath, FileShare.Read, FileAccess.Read, removing =>
            {
                EnsureReviewedCopy(candidate.FullPath, removing[0].Handle, candidateIdentity, candidate.SizeBytes,
                    candidate.CreatedUtc, candidate.ModifiedUtc);
                return Fingerprint(removing);
            });
            if (actual != expected)
                throw new IOException("Las copias difieren en el contenido principal o en los flujos adicionales. Se conservan ambas.");
            protection.EnsurePathAllowed(retainedPath);
            EnsureReviewedCopy(retainedPath, kept[0].Handle, retained.Identity, retained.SizeBytes, retained.CreatedUtc, retained.ModifiedUtc);
            return apply();
        });
    }

    private static void EnsureReviewedCopy(string path, FileStream held, FileIdentity identity, long size,
        DateTime created, DateTime modified)
    {
        var reader = new FileStorageInfoReader();
        var storage = reader.Read(path, size);
        var handle = held.SafeFileHandle;
        var opened = FileStorageInfoReader.Read(handle, size);
        if ((storage.Identity ?? storage.PathIdentity) != identity || storage.LinkCount != 1 ||
            (opened.Identity ?? opened.PathIdentity) != identity || opened.LinkCount != 1 ||
            File.GetCreationTimeUtc(handle) != created || File.GetLastWriteTimeUtc(handle) != modified)
            throw new IOException("Una de las copias cambió después del análisis. Vuelve a revisar ambos archivos.");
    }

    private static T WithStreams<T>(string path, FileShare share, FileAccess access, Func<List<DataStream>, T> use)
    {
        var streams = new List<DataStream>();
        try
        {
            // Open the main stream first to stabilize the file and then enumerate and hold named streams.
            streams.Add(new(DefaultStream, new FileStream(path, FileMode.Open, access, share)));
            foreach (var name in GetStreamNames(path))
            {
                if (name == DefaultStream) continue;
                streams.Add(new(name, new FileStream(@"\\?\" + path + name, FileMode.Open, access, share)));
            }
            return use(streams);
        }
        finally
        {
            foreach (var stream in streams) stream.Handle.Dispose();
        }
    }

    private static string Fingerprint(List<DataStream> streams)
    {
        var manifest = streams.OrderBy(stream => stream.Name, StringComparer.Ordinal)
            .Select(stream => new { stream.Name, Digest = Convert.ToHexString(SHA256.HashData(stream.Handle)) });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(manifest)));
    }

    private static IReadOnlyList<string> GetStreamNames(string path)
    {
        var search = FindFirstStreamW(@"\\?\" + path, 0, out var data, 0);
        if (search == new IntPtr(-1))
        {
            var error = Marshal.GetLastWin32Error();
            if (error is ErrorHandleEof or ErrorInvalidParameter) return [];
            throw new IOException("No se pudieron comprobar los flujos de datos.", new Win32Exception(error));
        }

        try
        {
            var names = new List<string>();
            do
            {
                if (names.Count >= 1024 || !data.Name.StartsWith(':') || !data.Name.EndsWith(":$DATA", StringComparison.Ordinal))
                    throw new IOException("No se pudo verificar la lista de flujos de datos.");
                names.Add(data.Name);
            } while (FindNextStreamW(search, out data));
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorHandleEof)
                throw new IOException("La lista de flujos de datos quedó incompleta.", new Win32Exception(error));
            return names;
        }
        finally { FindClose(search); }
    }

    private sealed record DataStream(string Name, FileStream Handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamData
    {
        public long Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)] public string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr FindFirstStreamW(string fileName, int infoLevel, out StreamData data, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(IntPtr handle, out StreamData data);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr handle);
}
