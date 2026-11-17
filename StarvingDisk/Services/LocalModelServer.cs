using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static StarvingDisk.Services.WindowsProcessStartup;

namespace StarvingDisk.Services;

internal sealed class LocalModelServer : IDisposable
{
    private static readonly HttpClient HealthClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(1)
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 1024 };

    private readonly Process _process;
    private readonly PreviewProcessJob _job;
    private int _disposed;

    private LocalModelServer(Process process, PreviewProcessJob job, int port, string apiKey)
    { _process = process; _job = job; Port = port; ApiKey = apiKey; }

    internal int Port { get; }
    internal int ProcessId => _process.Id;
    internal string ApiKey { get; }

    internal static async Task<LocalModelServer> StartAsync(string executable, string model, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateInputs(executable, model);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port;
        try { port = ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }

        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        foreach (var setting in info.Environment.Keys.Where(name => name.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(setting);
        foreach (var argument in new[] { "--host", "127.0.0.1", "--port", port.ToString(CultureInfo.InvariantCulture), "--model", model,
            "--api-key", key, "--ctx-size", "4096", "--threads", Math.Clamp(Environment.ProcessorCount, 1, 4).ToString(CultureInfo.InvariantCulture),
            "--offline", "--no-webui", "--log-disable" }) info.ArgumentList.Add(argument);

        var job = PreviewProcessJob.ForLocalModel();
        Process? process = null;
        try
        {
            process = StartInJob(info, job.Handle);
            var server = new LocalModelServer(process, job, port, key);
            await server.WaitUntilReadyAsync(token).ConfigureAwait(false);
            return server;
        }
        catch
        {
            job.Dispose();
            process?.Dispose();
            throw;
        }
    }

    private static Process StartInJob(ProcessStartInfo info, SafeFileHandle job)
    {
        const int jobList = 0x2000d;
        const uint extendedStartup = 0x00080000, noWindow = 0x08000000, unicodeEnvironment = 0x00000400;
        var size = UIntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        var attributes = Marshal.AllocHGlobal(checked((int)size.ToUInt64()));
        var initialized = false;
        var jobs = IntPtr.Zero;
        var environment = IntPtr.Zero;
        try
        {
            if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size)) throw NativeFailure();
            initialized = true;
            jobs = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(jobs, job.DangerousGetHandle());
            if (!UpdateProcThreadAttribute(attributes, 0, (IntPtr)jobList, jobs, (UIntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw NativeFailure();
            var variables = string.Join('\0', info.Environment.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => pair.Key + "=" + pair.Value)) + "\0\0";
            environment = Marshal.StringToHGlobalUni(variables);
            var command = new StringBuilder(Quote(info.FileName) + " " + string.Join(' ', info.ArgumentList.Select(Quote)));
            var startup = new StartupInfoEx { Info = new StartupInfo { Size = (uint)Marshal.SizeOf<StartupInfoEx>() }, Attributes = attributes };
            if (!CreateProcessW(info.FileName, command, IntPtr.Zero, IntPtr.Zero, false, extendedStartup | noWindow | unicodeEnvironment,
                environment, info.WorkingDirectory, ref startup, out var created)) throw NativeFailure();
            using var process = new SafeFileHandle(created.Process, true);
            using var thread = new SafeFileHandle(created.Thread, true);
            return Process.GetProcessById((int)created.ProcessId);
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(jobs);
            Marshal.FreeHGlobal(environment);
            GC.KeepAlive(job);
        }

        static Win32Exception NativeFailure() => new(Marshal.GetLastWin32Error());
    }

    internal static void ValidateInputs(string executable, string model)
    {
        static bool IsLocal(string path) => Path.IsPathFullyQualified(path) &&
            !path.StartsWith(@"\\", StringComparison.Ordinal) && path.IndexOf(':', 2) < 0;
        if (!IsLocal(executable) || !string.Equals(Path.GetFileName(executable), "llama-server.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(executable)) throw new IOException("Elige el archivo llama-server.exe de una instalación local de confianza.");
        if (!IsLocal(model) || !string.Equals(Path.GetExtension(model), ".gguf", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(model)) throw new IOException("Elige un modelo .gguf local.");
        using var stream = File.OpenRead(model);
        Span<byte> header = stackalloc byte[4];
        if (stream.ReadAtLeast(header, header.Length, false) != header.Length || !header.SequenceEqual("GGUF"u8))
            throw new IOException("El archivo seleccionado no tiene una cabecera GGUF válida.");
    }

    private async Task WaitUntilReadyAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (_process.HasExited)
                    throw new IOException($"llama-server terminó durante el arranque (código {_process.ExitCode}). Comprueba que el motor y el modelo sean compatibles.");
                if (OwnsListener(Port, _process.Id))
                {
                    try
                    {
                        using var response = await HealthClient.GetAsync($"http://127.0.0.1:{Port}/health", deadline.Token).ConfigureAwait(false);
                        if (response.IsSuccessStatusCode) { EnsureListening(); return; }
                    }
                    catch (HttpRequestException) { }
                    catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }
                }
                await Task.Delay(300, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new IOException("El motor local tardó demasiado en cargar el modelo."); }
    }

    internal void EnsureListening()
    {
        if (Volatile.Read(ref _disposed) != 0 || _process.HasExited || !OwnsListener(Port, _process.Id))
            throw new IOException("StarvingDisk perdió la conexión con el motor que inició. Vuelve a iniciarlo.");
    }

    private static bool OwnsListener(int port, int pid)
    {
        const uint insufficientBuffer = 122;
        const int ipv4 = 2, ownerPidListener = 3, rowBytes = 6 * sizeof(uint);
        var size = 0;
        var result = GetExtendedTcpTable(IntPtr.Zero, ref size, false, ipv4, ownerPidListener, 0);
        for (var attempt = 0; result == insufficientBuffer && attempt < 3 && size is > 0 and <= 4 * 1024 * 1024; attempt++)
        {
            var capacity = size;
            var buffer = Marshal.AllocHGlobal(capacity);
            try
            {
                result = GetExtendedTcpTable(buffer, ref size, false, ipv4, ownerPidListener, 0);
                if (result != 0) continue;
                var rows = Marshal.ReadInt32(buffer);
                for (var row = 0; row < rows && sizeof(uint) + (row + 1) * rowBytes <= capacity; row++)
                {
                    var entry = IntPtr.Add(buffer, sizeof(uint) + row * rowBytes);
                    // IPv4 and the leading 16 bits of the port are represented in network byte order.
                    var listenerPort = (ushort)IPAddress.NetworkToHostOrder((short)Marshal.ReadInt32(entry, 8));
                    if (listenerPort == port && Marshal.ReadInt32(entry, 4) == 0x0100007f && Marshal.ReadInt32(entry, 20) == pid)
                        return true;
                }
                return false;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        if (result != 0) throw new Win32Exception((int)result);
        return false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _job.Dispose();
        _process.Dispose();
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order,
        int family, int tableClass, uint reserved);
}
