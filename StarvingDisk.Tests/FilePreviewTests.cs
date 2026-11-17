using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private FileItem PreviewBytes(string name, byte[] bytes)
    {
        var file = CreateFile("Preview/" + name);
        File.WriteAllBytes(file.FullPath, bytes);
        File.SetLastWriteTimeUtc(file.FullPath, DateTime.UtcNow.AddDays(-90));
        return Snapshot(file.FullPath);
    }
    private FileItem PreviewImage(string name = "foto.png", int width = 64, int height = 32)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        { pixels[i] = 20; pixels[i + 1] = 130; pixels[i + 2] = 220; pixels[i + 3] = 255; }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        BitmapEncoder encoder = name.EndsWith(".jpg") ? new JpegBitmapEncoder() : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return PreviewBytes(name, stream.ToArray());
    }

    [Theory]
    [InlineData("utf8")]
    [InlineData("utf8bom")]
    [InlineData("utf16le")]
    [InlineData("utf16be")]
    public async Task PreviewReadsRealUnicodeTextWithSupportedEncodings(string kind)
    {
        const string text = "Cálculo ñ · 中文 · 😀\r\nSegunda línea";
        Encoding encoding = kind switch
        {
            "utf16le" => new UnicodeEncoding(false, true, true),
            "utf16be" => new UnicodeEncoding(true, true, true),
            "utf8bom" => new UTF8Encoding(true, true),
            _ => new UTF8Encoding(false, true)
        };
        var file = PreviewBytes("notas.txt", encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray());
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal(text, result.Text);
        Assert.False(result.IsTruncated);
    }

    [Fact]
    public async Task PreviewDisplaysMarkupAndFormulasAsLiteralReadOnlyText()
    {
        const string text = "<!DOCTYPE x><script>alert('no ejecutar')</script>\n=SUM(A1:A2)";
        var file = PreviewBytes("literal.xml", Encoding.UTF8.GetBytes(text));
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(text, result.Text);
        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal(text, File.ReadAllText(file.FullPath));
    }

    [Fact]
    public async Task PreviewBoundsBytesCharsAndLinesWithoutClaimingCompleteContent()
    {
        var file = PreviewBytes("grande.txt", Encoding.UTF8.GetBytes(string.Join("\n", Enumerable.Repeat("línea de ejemplo", 500))));
        using var service = new FilePreviewService(new() { MaxTextBytes = 100, MaxTextChars = 30, MaxTextLines = 1 });
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal(100, result.BytesRead);
        Assert.InRange(result.Text.Length, 1, 30);
        Assert.True(result.IsTruncated);
        Assert.Equal(1, result.Text.Count(ch => ch == '\n'));
    }

    [Fact]
    public async Task TruncatingInsideMultibyteCharacterDoesNotInventCorruption()
    {
        var file = PreviewBytes("corte.txt", Encoding.UTF8.GetBytes("AAAAA😀final"));
        using var service = new FilePreviewService(new() { MaxTextBytes = 7 });
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal("AAAAA", result.Text);
        Assert.True(result.IsTruncated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BinaryOrInvalidUtf8TextFailsWithoutLaunchingAnything(bool invalid)
    {
        var file = PreviewBytes("binario.txt", invalid ? [0xC3, 0x28] : [65, 0, 66]);
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.None, result.Kind);
        Assert.Empty(result.Text);
    }

    [Fact]
    public async Task EmptyTextIsARealEmptyPreview()
    {
        var file = PreviewBytes("vacio.txt", []);
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Empty(result.Text);
        Assert.Contains("vacío", result.Status);
    }

    [Theory]
    [InlineData("foto.png")]
    [InlineData("foto.jpg")]
    public async Task PreviewDecodesRealImageAndReturnsDetachedFrozenPixels(string name)
    {
        var file = PreviewImage(name);
        var original = File.ReadAllBytes(file.FullPath);
        using var service = new FilePreviewService(new() { ThumbnailEdge = 32 });
        var result = await service.LoadAsync(file);
        Assert.True(result.Kind == FilePreviewKind.Image, result.Status);
        Assert.Equal(64, result.Width);
        Assert.Equal(32, result.Height);
        Assert.NotNull(result.Image);
        Assert.True(result.Image.IsFrozen);
        Assert.InRange(result.Image.PixelWidth, 1, 32);
        Assert.InRange(result.Image.PixelHeight, 1, 32);
        var pixel = new byte[result.Image.PixelWidth * result.Image.PixelHeight * 4];
        result.Image.CopyPixels(pixel, result.Image.PixelWidth * 4, 0);
        Assert.True(pixel[2] > 100); // Actual red content, not a placeholder or empty rectangle.
        Assert.Equal(original, File.ReadAllBytes(file.FullPath));
        using var exclusive = new FileStream(file.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite); // Neither the cache nor WPF keeps the source file locked.
    }

    [Fact]
    public async Task CorruptImageFailsSafelyWithNoPlaceholder()
    {
        var file = PreviewBytes("rota.png", Encoding.UTF8.GetBytes("esto no es una imagen"));
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.None, result.Kind);
        Assert.Null(result.Image);
    }

    [Fact]
    public async Task PixelBombHeaderIsRejectedBeforeNativeDecode()
    {
        var file = PreviewImage();
        var bytes = File.ReadAllBytes(file.FullPath);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), 1_000_000);
        file = PreviewBytes("enorme.png", bytes);
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.None, result.Kind);
        Assert.Contains("límite", result.Status);
        Assert.Null(result.Image);
    }

    [Fact]
    public async Task OversizedImageIsNotReadForPreview()
    {
        var file = PreviewImage();
        using var service = new FilePreviewService(new() { MaxImageBytes = 32 });
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.None, result.Kind);
        Assert.Equal(0, result.BytesRead);
    }

    [Theory]
    [InlineData("archivo.exe")]
    [InlineData("archivo.ps1")]
    [InlineData("archivo.svg")]
    [InlineData("archivo.pdf")]
    public async Task UnsupportedTypesDoNotReadOrExecuteContent(string name)
    {
        var file = PreviewBytes(name, Encoding.UTF8.GetBytes("contenido que no debe ejecutarse"));
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.None, result.Kind);
        Assert.Equal(0, result.BytesRead);
        Assert.Null(result.Image);
    }

    [Fact]
    public async Task ProtectedTreeAndLockedSourceNeverProduceContent()
    {
        var protectedFile = CreateFile("AppData/privado.txt", "datos internos");
        var file = PreviewBytes("bloqueado.txt", Encoding.UTF8.GetBytes("datos"));
        using var service = new FilePreviewService();
        Assert.Equal(FilePreviewKind.None, (await service.LoadAsync(protectedFile)).Kind);
        using var locked = new FileStream(file.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(FilePreviewKind.None, (await service.LoadAsync(file)).Kind);
    }

    [Fact]
    public async Task PersonalProtectionStillAllowsReadOnlyInspection()
    {
        var file = PreviewBytes("importante.txt", Encoding.UTF8.GetBytes("conservar"));
        file.IsProtected = true;
        file.UserDecision = FileDecision.Protect;
        using var service = new FilePreviewService();
        Assert.Equal("conservar", (await service.LoadAsync(file)).Text);
        Assert.Equal("conservar", File.ReadAllText(file.FullPath));
    }

    [Fact]
    public async Task ChangedSnapshotRequiresAnotherAnalysis()
    {
        var file = PreviewBytes("cambio.txt", Encoding.UTF8.GetBytes("antes"));
        File.AppendAllText(file.FullPath, "después");
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.Equal(FilePreviewKind.None, result.Kind);
        Assert.Contains("cambió", result.Status);
    }

    [Fact]
    public async Task ContentCacheDoesNotServeStaleTextWithPreservedSizeAndTimestamp()
    {
        var file = PreviewBytes("cache.txt", Encoding.UTF8.GetBytes("AAAA"));
        using var service = new FilePreviewService(new() { CacheCapacity = 2 });
        var first = await service.LoadAsync(file);
        Assert.Same(first, await service.LoadAsync(file));
        File.WriteAllText(file.FullPath, "BBBB");
        File.SetLastWriteTimeUtc(file.FullPath, file.ModifiedUtc);
        Assert.Equal("BBBB", (await service.LoadAsync(file)).Text);
        Assert.Equal(2, service.CachedCount);
        var third = PreviewBytes("otro.txt", Encoding.UTF8.GetBytes("CCCC"));
        await service.LoadAsync(third);
        Assert.Equal(2, service.CachedCount);
        service.Dispose();
        Assert.Equal(0, service.CachedCount);
    }

    [Fact]
    public async Task ExplicitCancellationDoesNotReturnAnApparentlyReadyPreview()
    {
        var file = PreviewBytes("cancelar.txt", Encoding.UTF8.GetBytes("texto"));
        using var service = new FilePreviewService();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.LoadAsync(file, cancellation.Token));
    }

    [Theory]
    [InlineData("foto.png")]
    [InlineData("foto.jpg")]
    public async Task PreviewStripsAncillaryMetadataBeforeDecodingWithoutChangingSource(string name)
    {
        var original = File.ReadAllBytes(PreviewImage(name).FullPath);
        var payload = Encoding.ASCII.GetBytes("private-metadata-marker");
        byte[] metadata;
        var insertion = name.EndsWith(".png") ? 33 : 2;
        if (insertion == 33)
        {
            metadata = new byte[payload.Length + 12];
            BinaryPrimitives.WriteInt32BigEndian(metadata, payload.Length);
            "tEXt"u8.CopyTo(metadata.AsSpan(4));
            payload.CopyTo(metadata, 8);
            // Deliberately invalid ancillary CRC: the decoder must never receive this metadata chunk.
        }
        else
        {
            metadata = new byte[payload.Length + 4];
            metadata[0] = 0xFF; metadata[1] = 0xFE;
            BinaryPrimitives.WriteUInt16BigEndian(metadata.AsSpan(2), (ushort)(payload.Length + 2));
            payload.CopyTo(metadata, 4);
        }
        var raw = original[..insertion].Concat(metadata).Concat(original[insertion..]).ToArray();
        var prepared = PreviewImageInput.Prepare(raw, Path.GetExtension(name), new(), CancellationToken.None);
        Assert.DoesNotContain("private-metadata-marker", Encoding.ASCII.GetString(prepared.Bytes));
        var file = PreviewBytes("metadata-" + name, raw);
        using var service = new FilePreviewService();
        Assert.Equal(FilePreviewKind.Image, (await service.LoadAsync(file)).Kind);
        Assert.Equal(raw, File.ReadAllBytes(file.FullPath));
    }

    [Theory]
    [InlineData("foto.png")]
    [InlineData("foto.jpg")]
    public async Task PreviewRejectsTruncatedImageContainers(string name)
    {
        var original = File.ReadAllBytes(PreviewImage(name).FullPath);
        var file = PreviewBytes("truncated-" + name, original[..^2]);
        using var service = new FilePreviewService();
        Assert.Equal(FilePreviewKind.None, (await service.LoadAsync(file)).Kind);
    }

    [Fact]
    public async Task AWorkerCrashDoesNotPreventTheNextRealImagePreview()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<IOException>(() => PreviewWorkerProcess.RunAsync(async (process, _, token) =>
        {
            process.Kill();
            return await PreviewWorkerProcess.ReadPixelsAsync(process.StandardOutput.BaseStream, 512, token);
        }, timeout.Token));
        var file = PreviewImage();
        using var service = new FilePreviewService();
        var result = await service.LoadAsync(file);
        Assert.True(result.Kind == FilePreviewKind.Image, result.Status);
    }

    [Fact]
    public async Task MapSelectionUsesPreviewAndNavigationClearsIt()
    {
        var file = PreviewBytes("seleccion.txt", Encoding.UTF8.GetBytes("texto de selección"));
        using var map = new DiskMapViewModel();
        map.Reload([new(file)], Path.GetDirectoryName(file.FullPath)!, null);
        map.ActivateCommand.Execute(Assert.Single(map.Nodes));
        await map.Preview.PendingLoad;
        Assert.Equal("texto de selección", map.Preview.Result!.Text);
        map.GoToCrumbCommand.Execute(map.Breadcrumbs[0]);
        Assert.Null(map.Preview.Result);
        Assert.False(map.Preview.IsLoading);
    }
}

public sealed class PreviewSelectionTests
{
    private sealed class ControlledService : IFilePreviewService
    {
        public Dictionary<string, TaskCompletionSource<FilePreviewResult>> Pending { get; } = [];
        public int Calls { get; private set; }
        public Task<FilePreviewResult> LoadAsync(FileItem file, CancellationToken token = default)
        {
            Calls++;
            var completion = new TaskCompletionSource<FilePreviewResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[file.Name] = completion;
            return completion.Task; // Deliberately ignores cancellation to model a native decoder already in progress.
        }
    }
    private static FileItem File(string name) => new() { FullPath = "C:\\Preview\\" + name, Name = name, Extension = ".txt" };

    [Fact]
    public async Task LateResultFromPreviousSelectionNeverReplacesCurrentFile()
    {
        var service = new ControlledService();
        using var vm = new FilePreviewViewModel(service, TimeSpan.Zero);
        vm.Select(File("anterior"));
        var old = vm.PendingLoad;
        vm.Select(File("actual"));
        service.Pending["actual"].SetResult(new(FilePreviewKind.Text, "actual", "texto actual"));
        await vm.PendingLoad;
        service.Pending["anterior"].SetResult(new(FilePreviewKind.Text, "viejo", "texto anterior"));
        await old;
        Assert.Equal("texto actual", vm.Result!.Text);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task LeavingSelectionCancelsAndDiscardsLaterContent()
    {
        var service = new ControlledService();
        using var vm = new FilePreviewViewModel(service, TimeSpan.Zero);
        vm.Select(File("archivo"));
        var pending = vm.PendingLoad;
        vm.Select(null);
        service.Pending["archivo"].SetResult(new(FilePreviewKind.Text, "tardío", "no mostrar"));
        await pending;
        Assert.Null(vm.Result);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task DebounceDoesNotReadFilesThatWereImmediatelyAbandoned()
    {
        var service = new ControlledService();
        using var vm = new FilePreviewViewModel(service, TimeSpan.FromMilliseconds(100));
        vm.Select(File("primero")); var first = vm.PendingLoad;
        vm.Select(File("segundo")); var second = vm.PendingLoad;
        vm.Select(null);
        await Task.WhenAll(first, second);
        Assert.Equal(0, service.Calls);
    }
}
