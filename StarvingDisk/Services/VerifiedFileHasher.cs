using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed record VerifiedFileHash(string Hash, FileIdentity Identity);
public sealed class FileVerificationException(DuplicateIssueKind kind, string message) : IOException(message)
{
    public DuplicateIssueKind Kind { get; } = kind;
}

/// <summary>Full SHA-256, bounded memory, cancellable reads. Writers/deletion are denied while reading.</summary>
public sealed class VerifiedFileHasher
{
    public const int BlockSize = 128 * 1024;
    private readonly FileStorageInfoReader _storage = new();
    private readonly ProtectionService _protection = new();

    public async Task<VerifiedFileHash> HashAsync(FileItem file, CancellationToken token = default,
        IProgress<long>? bytesRead = null)
    {
        token.ThrowIfCancellationRequested();
        EnsureAllowed(file.FullPath);
        using var stream = Open(file.FullPath);
        var identity = ValidateOpened(file, stream, file.StorageInfo?.Identity ?? file.ExternalDuplicate?.SourceIdentity);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            long total = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(buffer.AsMemory(0, BlockSize), token).ConfigureAwait(false);
                if (read == 0) break;
                hash.AppendData(buffer, 0, read);
                total += read;
                bytesRead?.Report(total);
                token.ThrowIfCancellationRequested();
            }
            if (total != file.SizeBytes)
                throw new FileVerificationException(DuplicateIssueKind.Changed, "El tamaño cambió durante la lectura. Vuelve a analizar.");
            ValidateOpened(file, stream, identity);
            token.ThrowIfCancellationRequested();
            return new(Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), identity);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    public void Validate(FileItem file, VerifiedFileHash hash)
    {
        EnsureAllowed(file.FullPath);
        using var stream = Open(file.FullPath);
        ValidateOpened(file, stream, hash.Identity);
    }
    private void EnsureAllowed(string path)
    {
        if (_protection.GetPathProtectionReason(path) is { } reason)
            throw new FileVerificationException(DuplicateIssueKind.Protected, reason);
    }
    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
        BlockSize, FileOptions.SequentialScan | FileOptions.Asynchronous);

    private FileIdentity ValidateOpened(FileItem file, FileStream stream, FileIdentity? expectedIdentity)
    {
        var info = new FileInfo(file.FullPath);
        if (!info.Exists || stream.Length != file.SizeBytes || info.Length != file.SizeBytes ||
            info.CreationTimeUtc != file.CreatedUtc || info.LastWriteTimeUtc != file.ModifiedUtc)
            throw new FileVerificationException(DuplicateIssueKind.Changed, "El archivo cambió desde el análisis. Vuelve a analizar.");
        var storage = _storage.Read(file.FullPath, file.SizeBytes);
        if (storage.Identity is not { } identity)
            throw new FileVerificationException(DuplicateIssueKind.IdentityUnavailable, storage.Issue ?? "Identidad no verificable.");
        if (storage.LinkCount is not 1)
            throw new FileVerificationException(DuplicateIssueKind.SharedIdentity, "Varias rutas comparten este archivo o su número de enlaces no es verificable.");
        if (expectedIdentity is { } expected && identity != expected)
            throw new FileVerificationException(DuplicateIssueKind.Changed, "La identidad del archivo cambió. Vuelve a analizar.");
        return identity;
    }
    public static FileItem Capture(string path, FileStorageInfo? storage = null, string? hash = null) =>
        Capture(new FileInfo(path), storage, hash);

    internal static FileItem Capture(FileInfo info, FileStorageInfo? storage = null, string? hash = null) =>
        new() { FullPath = info.FullName, Name = info.Name, Extension = info.Extension,
            SizeBytes = info.Length, CreatedUtc = info.CreationTimeUtc, ModifiedUtc = info.LastWriteTimeUtc,
            StorageInfo = storage, Hash = hash };
    public static void ReportFailure(DuplicateDetectionReport report, string path, Exception error) =>
        report.AddIssue(path, error is FileVerificationException failure ? failure.Kind : DuplicateIssueKind.Unreadable,
            error is FileVerificationException ? error.Message : "No se pudo leer o verificar el archivo. Puede estar bloqueado, desconectado o sin permisos.");

    public static void ClearPreviousResult(FileItem file)
    {
        file.ExternalDuplicate = null;
        file.DuplicateToRetain = null;
        file.Hash = null;
        file.DuplicateGroupId = null;
        file.IsDuplicateKeeper = false;
        if (file.Category == FileCategory.Duplicates || file.SuggestedAction == SuggestedAction.KeepNewestDuplicate)
        {
            file.Category = FileCategory.Other;
            file.SuggestedAction = SuggestedAction.Review;
            file.Reason = "Duplicados pendientes de nueva verificación.";
            file.IsSafeSuggestion = false;
        }
    }
}
