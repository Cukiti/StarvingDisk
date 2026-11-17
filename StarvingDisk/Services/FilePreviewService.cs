using System.IO;
using System.Security.Cryptography;
using System.Text;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public interface IFilePreviewService
{
    Task<FilePreviewResult> LoadAsync(FileItem file, CancellationToken token = default);
}

public sealed class FilePreviewService : IFilePreviewService, IDisposable
{
    private static readonly SemaphoreSlim Reads = new(2);
    private static readonly SemaphoreSlim Decoder = new(1);
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".md", ".csv", ".json", ".log", ".ini", ".xml", ".yaml", ".yml" };
    private readonly FilePreviewOptions _options;
    private readonly object _sync = new();
    private readonly LinkedList<(string Key, FilePreviewResult Result)> _cache = [];
    private bool _disposed;
    public int CachedCount { get { lock (_sync) return _cache.Count; } }
    public FilePreviewService(FilePreviewOptions? options = null)
    { _options = options ?? new(); _options.Validate(); }

    public async Task<FilePreviewResult> LoadAsync(FileItem file, CancellationToken token = default)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(_options.TimeBudget);
        try { return await Task.Run(() => LoadCoreAsync(file, budget.Token), budget.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new(FilePreviewKind.None, "La vista previa excedió su tiempo de espera. Puedes volver a intentarlo."); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Security.SecurityException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        { return new(FilePreviewKind.None, ex is InvalidDataException ? ex.Message : "No se pudo leer la vista previa. El archivo puede estar bloqueado, desconectado o no ser compatible."); }
    }
    private async Task<FilePreviewResult> LoadCoreAsync(FileItem file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var extension = Path.GetExtension(file.FullPath).ToLowerInvariant();
        var isImage = extension is ".png" or ".jpg" or ".jpeg";
        if (!isImage && !TextExtensions.Contains(extension))
            return new(FilePreviewKind.None, "Formato sin vista previa integrada. Puedes abrirlo voluntariamente desde Detalles.");
        await Reads.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_disposed) throw new ObjectDisposedException(nameof(FilePreviewService));
            if (new ProtectionService().GetPathProtectionReason(file.FullPath) is not null)
                return new(FilePreviewKind.None, "Esta ruta, enlace o contenido no disponible localmente no admite vista previa.");
            if (isImage && file.SizeBytes > _options.MaxImageBytes)
                return new(FilePreviewKind.None, $"La imagen supera el límite de {ClassificationService.FormatBytes(_options.MaxImageBytes)} para vista previa.");
            var maxBytes = isImage ? _options.MaxImageBytes : _options.MaxTextBytes;
            var input = await ReadSnapshotAsync(file, maxBytes, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var truncated = file.SizeBytes > input.Length;
            var key = extension + ":" + truncated + ":" + Convert.ToHexString(SHA256.HashData(input));
            if (GetCached(key) is { } cached) return cached;
            FilePreviewResult result;
            if (isImage)
            {
                var prepared = PreviewImageInput.Prepare(input, extension, _options, token);
                await Decoder.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    result = await PreviewWorkerProcess.DecodeAsync(prepared, input.Length, extension, _options.ThumbnailEdge, token).ConfigureAwait(false);
                }
                finally { Decoder.Release(); }
            }
            else result = DecodeText(input, truncated);
            token.ThrowIfCancellationRequested();
            if (result.Kind != FilePreviewKind.None) PutCached(key, result);
            return result;
        }
        finally { Reads.Release(); }
    }
    private static async Task<byte[]> ReadSnapshotAsync(FileItem file, int maxBytes, CancellationToken token)
    {
        using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var reader = new FileStorageInfoReader();
        var before = ValidateSnapshot(file, stream, reader, file.StorageInfo?.Identity);
        var bytes = new byte[(int)Math.Min(file.SizeBytes, maxBytes)];
        var count = 0;
        while (count < bytes.Length)
        {
            token.ThrowIfCancellationRequested();
            var read = await stream.ReadAsync(bytes.AsMemory(count), token).ConfigureAwait(false);
            if (read == 0) throw new InvalidDataException("El archivo cambió durante la lectura. Vuelve a analizar.");
            count += read;
        }
        ValidateSnapshot(file, stream, reader, before);
        return bytes;
    }
    private static FileIdentity ValidateSnapshot(FileItem file, FileStream stream, FileStorageInfoReader reader, FileIdentity? expected)
    {
        var info = new FileInfo(file.FullPath);
        if (!info.Exists || stream.Length != file.SizeBytes || info.Length != file.SizeBytes ||
            info.CreationTimeUtc != file.CreatedUtc || info.LastWriteTimeUtc != file.ModifiedUtc)
            throw new InvalidDataException("El archivo cambió desde el análisis. Vuelve a analizar antes de previsualizarlo.");
        var storage = reader.Read(file.FullPath, file.SizeBytes);
        if (storage.Identity is not { } identity) throw new InvalidDataException("No se pudo verificar la identidad del archivo para vista previa.");
        if (expected is { } id && id != identity) throw new InvalidDataException("La identidad del archivo cambió. Vuelve a analizar.");
        return identity;
    }
    private FilePreviewResult DecodeText(byte[] bytes, bool truncated)
    {
        Encoding encoding = new UTF8Encoding(false, true);
        var skip = 0;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 }) || bytes.AsSpan().StartsWith(new byte[] { 0, 0, 0xFE, 0xFF }))
            return new(FilePreviewKind.None, "UTF-32 no está admitido en esta primera versión.");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) skip = 3;
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) { encoding = new UnicodeEncoding(false, true, true); skip = 2; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) { encoding = new UnicodeEncoding(true, true, true); skip = 2; }
        var chars = new char[_options.MaxTextChars + 1];
        try
        {
            encoding.GetDecoder().Convert(bytes.AsSpan(skip), chars, !truncated, out var usedBytes, out var usedChars, out _);
            truncated |= usedBytes < bytes.Length - skip || usedChars > _options.MaxTextChars;
            var count = Math.Min(usedChars, _options.MaxTextChars);
            if (count > 0 && char.IsHighSurrogate(chars[count - 1])) { count--; truncated = true; }
            var text = new string(chars, 0, count);
            if (text.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')))
                return new(FilePreviewKind.None, "El contenido parece binario o contiene controles no compatibles con texto plano.");
            var lines = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\n' && (text[i] != '\r' || i + 1 < text.Length && text[i + 1] == '\n')) continue;
                if (++lines >= _options.MaxTextLines && i + 1 < text.Length)
                { text = text[..(i + 1)]; truncated = true; break; }
            }
            return new(FilePreviewKind.Text, bytes.Length == 0 ? "Texto vacío · solo lectura"
                : $"{(truncated ? "Fragmento de texto" : "Texto completo leído")} · {encoding.WebName} · solo lectura",
                text, IsTruncated: truncated, BytesRead: bytes.Length);
        }
        catch (DecoderFallbackException)
        { return new(FilePreviewKind.None, "Codificación no compatible o texto dañado. Se admite UTF-8 y UTF-16 con BOM."); }
    }
    private FilePreviewResult? GetCached(string key)
    {
        lock (_sync)
        {
            var item = _cache.First;
            while (item is not null)
            {
                if (item.Value.Key == key) { _cache.Remove(item); _cache.AddFirst(item); return item.Value.Result; }
                item = item.Next;
            }
            return null;
        }
    }
    private void PutCached(string key, FilePreviewResult result)
    {
        lock (_sync)
        {
            if (_disposed || _options.CacheCapacity == 0) return;
            var existing = _cache.First;
            while (existing is not null)
            { if (existing.Value.Key == key) { _cache.Remove(existing); break; } existing = existing.Next; }
            _cache.AddFirst((key, result));
            while (_cache.Count > _options.CacheCapacity) _cache.RemoveLast();
        }
    }
    public void Dispose() { lock (_sync) { _disposed = true; _cache.Clear(); } }
}
