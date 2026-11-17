using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

internal static class PreviewWorkerProcess
{
    internal static async Task<FilePreviewResult> DecodeAsync(PreviewImageInput input, int bytesRead, string extension, int edge, CancellationToken token, string? executablePath = null)
    {
        var frame = await RunAsync(async (process, _, ct) =>
        {
            var header = new byte[28];
            var fields = new[] { PreviewWorkerHost.RequestMagic, PreviewWorkerHost.Version, extension == ".png" ? 1 : 2, edge, input.Width, input.Height, input.Bytes.Length };
            for (var i = 0; i < fields.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(i * 4), fields[i]);
            await process.StandardInput.BaseStream.WriteAsync(header, ct).ConfigureAwait(false);
            await process.StandardInput.BaseStream.WriteAsync(input.Bytes, ct).ConfigureAwait(false);
            process.StandardInput.Close();
            return await ReadPixelsAsync(process.StandardOutput.BaseStream, edge, ct).ConfigureAwait(false);
        }, token, executablePath).ConfigureAwait(false);
        // Only bounded, validated raw pixels enter WPF in the parent. No image codec runs here.
        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Pbgra32, null, frame.Pixels, checked(frame.Width * 4));
        bitmap.Freeze();
        return new(FilePreviewKind.Image, $"{(extension == ".png" ? "PNG" : "JPEG")} · {input.Width} × {input.Height} px · miniatura estática, sin orientación EXIF ni perfil de color",
            Image: bitmap, BytesRead: bytesRead, Width: input.Width, Height: input.Height);
    }

    internal static async Task<T> RunAsync<T>(Func<PreviewContainerProcess, PreviewProcessJob, CancellationToken, Task<T>> exchange, CancellationToken token, string? executablePath = null)
    {
        token.ThrowIfCancellationRequested();
        var executable = Path.GetFullPath(executablePath ?? Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe"));
        if (!File.Exists(executable)) throw new IOException("No está disponible el proceso de vista previa. Repara la instalación.");
        using var sandbox = await PreviewAppContainer.CreateAsync(executable, token).ConfigureAwait(false);
        using var job = new PreviewProcessJob();
        using var process = PreviewContainerProcess.Start(sandbox, job, "--preview-worker");
        using var run = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cpuBudget = PreviewCpuBudget.WatchAsync(() => process.HasExited, process.ReadUserCpuTicks, job.Dispose, run.Token);
        var operation = ExchangeAsync();
        try
        {
            if (await Task.WhenAny(operation, cpuBudget).WaitAsync(token).ConfigureAwait(false) == cpuBudget)
                await cpuBudget.ConfigureAwait(false);
            var result = await operation.WaitAsync(token).ConfigureAwait(false);
            if (cpuBudget.IsFaulted) await cpuBudget.ConfigureAwait(false);
            if (process.ReadUserCpuTicks() >= PreviewProcessJob.CpuTime.Ticks)
                throw new IOException("La vista previa agotó su presupuesto de CPU.");
            return result;
        }
        finally
        {
            run.Cancel();
            // Close the Job first so even a stuck codec or child process is terminated.
            job.Dispose();
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException) { }
            // The watcher must stop before the retained process handle is disposed.
            try { await cpuBudget.ConfigureAwait(false); }
            catch (Exception) { /* Already surfaced by the race, or superseded by operation/cancellation. */ }
            _ = operation.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        async Task<T> ExchangeAsync()
        {
            var ct = run.Token;
            // The child waits for stdin. No image data is sent until its resource limits are enforced.
            var ready = new byte[8];
            await process.StandardOutput.BaseStream.ReadExactlyAsync(ready, ct).AsTask().WaitAsync(ct).ConfigureAwait(false);
            if (BinaryPrimitives.ReadInt32LittleEndian(ready) != PreviewWorkerHost.ReadyMagic ||
                BinaryPrimitives.ReadInt32LittleEndian(ready.AsSpan(4)) != PreviewWorkerHost.Version ||
                !PreviewWorkerSecurity.Read(process.Handle).IsHardened || !PreviewWorkerSecurity.ReadContainer(process.Handle).IsAppContainer)
                throw new IOException("El proceso de vista previa no confirmó permisos restringidos.");
            ct.ThrowIfCancellationRequested();
            var response = exchange(process, job, ct);
            var errors = DrainErrorsAsync(process.StandardError.BaseStream, ct);
            await Task.WhenAll(response, errors, process.WaitForExitAsync(ct)).WaitAsync(ct).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new IOException("El proceso de vista previa rechazó la imagen o excedió sus límites.");
            return await response.ConfigureAwait(false);
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string executable)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.Environment.Clear();
        foreach (var name in new[] { "SystemRoot", "WINDIR", "SystemDrive", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_X86", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS" })
            if (Environment.GetEnvironmentVariable(name) is { } value) info.Environment[name] = value;
        info.Environment["DOTNET_EnableDiagnostics"] = "0";
        return info;
    }

    private static async Task DrainErrorsAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[1024];
        var total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            if ((total += read) > 8192) throw new IOException("Respuesta de diagnóstico excesiva del proceso de vista previa.");
    }

    internal sealed record PixelFrame(int Width, int Height, byte[] Pixels);

    internal static async Task<PixelFrame> ReadPixelsAsync(Stream stream, int edge, CancellationToken token)
    {
        if (edge is < 1 or > PreviewWorkerHost.MaxEdge) throw new InvalidDataException("Límite de miniatura no válido.");
        var header = new byte[20];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var magic = BinaryPrimitives.ReadInt32LittleEndian(header);
        var version = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        var width = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
        var height = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12));
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16));
        if (magic != PreviewWorkerHost.ResponseMagic || version != PreviewWorkerHost.Version || width < 1 || height < 1 ||
            width > edge || height > edge || length != (long)width * height * 4)
            throw new InvalidDataException("El proceso devolvió una miniatura no válida.");
        var pixels = new byte[length];
        await stream.ReadExactlyAsync(pixels, token).ConfigureAwait(false);
        var extra = new byte[1];
        if (await stream.ReadAsync(extra, token).ConfigureAwait(false) != 0)
            throw new InvalidDataException("El proceso devolvió datos adicionales no admitidos.");
        return new(width, height, pixels);
    }
}
