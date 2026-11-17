using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using StarvingDisk.Models;
using StarvingDisk.Services;

// Deliberate bounded loads exist only in the verification executable, never the shipped worker.
internal static class ResourceLimitProbe
{
    private static long _sink;
    private sealed record ChildMemory(bool SmallAllocationSucceeded, bool OverLimitDenied, int Error, long RequestedBytes);
    private sealed record Outcome(string Mode, int WorkerPid, bool Hardened, uint LimitMessage, int ExitCode,
        long ElapsedMilliseconds, long ObservedUserCpuTicks, ChildMemory? Memory, bool SupervisorStopped);
    internal static void Run(string[] args)
    {
        if (args[0] == "--resource-limit-child")
        {
            if (args.Length != 2 || args[1] is not ("memory" or "cpu")) throw new ArgumentException("Carga de prueba inválida.");
            RunChild(args[1]);
            return;
        }
        RunParentAsync(ProbeReportFile.NewName("resource-limit-probe", args)).GetAwaiter().GetResult();
    }
    private static void RunChild(string mode)
    {
        using var self = Process.GetCurrentProcess();
        if (!PreviewWorkerSecurity.ReadContainer(self.Handle).IsAppContainer || !PreviewWorkerSecurity.ApplyToCurrentProcess().IsHardened)
            throw new IOException("La carga exige AppContainer y token restringido.");
        Console.WriteLine("resource-ready-v1"); Console.Out.Flush();
        if (Console.ReadLine() != "go") throw new IOException("No se autorizó la carga de prueba.");
        if (mode == "memory")
        {
            var small = VirtualAlloc(IntPtr.Zero, (UIntPtr)65536, 0x3000, 4);
            if (small == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!VirtualFree(small, UIntPtr.Zero, 0x8000)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var requested = PreviewProcessJob.MemoryBytes + 65536;
            var excess = VirtualAlloc(IntPtr.Zero, (UIntPtr)requested, 0x3000, 4);
            var error = excess == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            if (excess != IntPtr.Zero && !VirtualFree(excess, UIntPtr.Zero, 0x8000)) throw new Win32Exception(Marshal.GetLastWin32Error());
            // No pages are touched; a failed limit must not cause a large resident allocation.
            Console.WriteLine(JsonSerializer.Serialize(new ChildMemory(true, excess == IntPtr.Zero, error, requested)));
        }
        else
        {
            var clock = Stopwatch.StartNew();
            long value = 1;
            while (clock.Elapsed < TimeSpan.FromSeconds(15))
            {
                for (var i = 0; i < 100000; i++) value = unchecked(value * 6364136223846793005L + 1);
                Volatile.Write(ref _sink, value);
            }
            Environment.ExitCode = 82; // Reaching the safety ceiling is failure, never a successful CPU limit.
        }
    }
    private static async Task RunParentAsync(string reportName)
    {
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data", reportName));
        if (File.Exists(output)) throw new IOException("El informe de esta ejecución ya existe; se conserva sin reemplazarlo.");
        var results = new List<Outcome>();
        foreach (var mode in new[] { "memory", "cpu", "cpu-supervised" }) results.Add(await ExerciseAsync(mode));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var imagePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "StarvingDisk", "Assets", "app-256.png"));
        var bytes = await File.ReadAllBytesAsync(imagePath, timeout.Token);
        var input = PreviewImageInput.Prepare(bytes, ".png", new(), timeout.Token);
        var preview = await PreviewWorkerProcess.DecodeAsync(input, bytes.Length, ".png", 32, timeout.Token);
        if (preview.Kind != FilePreviewKind.Image || preview.Image is not { IsFrozen: true }) throw new IOException("Falló la miniatura posterior a las cargas.");
        AtomicJsonFile.Write(output, new { MemoryLimit = PreviewProcessJob.MemoryBytes, CpuUserTicks = PreviewProcessJob.CpuTime.Ticks,
            Results = results, NextImageDecoded = true }, keepBackup: false, maxBytes: 16384);
        Console.WriteLine("Recursos: memoria rechazada, CPU terminada por cuota nativa y por supervisor independiente, contadores medidos y miniatura posterior válida. Sin ventanas.");
        Console.WriteLine("Informe: " + output);
    }
    private static async Task<Outcome> ExerciseAsync(string mode)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var sandbox = await PreviewAppContainer.CreateAsync(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.UiPreview.exe"), timeout.Token);
        using var port = CreateIoCompletionPort(new IntPtr(-1), IntPtr.Zero, UIntPtr.Zero, 1);
        if (port.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        using var job = new PreviewProcessJob();
        job.AssociateCompletionPort(port); // Attach while the Job is empty to avoid startup races.
        using var child = PreviewContainerProcess.Start(sandbox, job, "--resource-limit-child", mode == "cpu-supervised" ? "cpu" : mode);
        using var monitorStop = new CancellationTokenSource();
        Task? monitor = null;
        var clock = Stopwatch.StartNew();
        try
        {
            var reader = new StreamReader(child.StandardOutput.BaseStream);
            var ready = await reader.ReadLineAsync(timeout.Token).AsTask().WaitAsync(timeout.Token);
            if (ready != "resource-ready-v1" || !PreviewWorkerSecurity.Read(child.Handle).IsHardened || !job.Contains(child.Handle))
                throw new IOException("El trabajador de carga no confirmó restricciones.");
            var token = PreviewWorkerSecurity.ReadContainer(child.Handle);
            if (!token.IsAppContainer || token.CapabilityCount != 0 || token.Sid != sandbox.Sid) throw new IOException("Identidad de carga incorrecta.");
            var limits = job.ReadLimits();
            if (limits.Memory != (ulong)PreviewProcessJob.MemoryBytes || limits.CpuTicks != PreviewProcessJob.CpuTime.Ticks)
                throw new IOException("Los límites consultados no coinciden.");
            if (mode == "cpu-supervised")
                monitor = PreviewCpuBudget.WatchAsync(() => child.HasExited, child.ReadUserCpuTicks, job.Dispose, monitorStop.Token);
            var errors = new StreamReader(child.StandardError.BaseStream).ReadToEndAsync(timeout.Token);
            await child.StandardInput.BaseStream.WriteAsync("go\n"u8.ToArray(), timeout.Token);
            child.StandardInput.Close();
            var output = reader.ReadToEndAsync(timeout.Token);
            await child.WaitForExitAsync(timeout.Token).WaitAsync(timeout.Token);
            if ((await errors).Length != 0) throw new IOException("La carga escribió un error inesperado.");
            var text = await output;
            ChildMemory? memory = null;
            if (mode == "memory")
            {
                memory = JsonSerializer.Deserialize<ChildMemory>(text);
                if (child.ExitCode != 0 || memory is not { SmallAllocationSucceeded: true, OverLimitDenied: true, Error: not 0 } || memory.RequestedBytes <= PreviewProcessJob.MemoryBytes)
                    throw new IOException("No se observó rechazo de la solicitud excesiva de memoria.");
            }
            else if ((mode != "cpu-supervised" && child.ExitCode == 0) || child.ExitCode == 82 || text.Length != 0)
                throw new IOException("La carga de CPU salió sin acreditar el límite.");
            var expected = mode == "memory" ? 9u : 2u;
            var supervised = false;
            if (monitor is not null)
            {
                try { await monitor; }
                catch (IOException) { supervised = true; }
                if (!supervised) throw new IOException("El supervisor no acreditó agotar el presupuesto de CPU.");
                expected = 0; // Closing the Job is distinct from a native CPU quota notification.
            }
            else await RequireNotificationAsync(port, child.Id, expected, timeout.Token);
            var userCpu = child.ReadUserCpuTicks();
            if (supervised && (userCpu < PreviewProcessJob.CpuTime.Ticks || userCpu > TimeSpan.FromSeconds(3).Ticks))
                throw new IOException("La reacción local del supervisor quedó fuera del intervalo esperado de 2–3 s de CPU.");
            return new(mode, child.Id, true, expected, child.ExitCode, clock.ElapsedMilliseconds, userCpu, memory, supervised);
        }
        finally
        {
            monitorStop.Cancel();
            job.Dispose(); // Watchdog cleanup must never be interpreted as successful limit enforcement.
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            if (monitor is not null) { try { await monitor; } catch (Exception) { } }
        }
    }
    private static async Task RequireNotificationAsync(SafeFileHandle port, int pid, uint expected, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(2))
        {
            for (var i = 0; i < 64; i++)
            {
                if (!GetQueuedCompletionStatus(port, out var message, out var key, out var process, 0))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != 258) throw new Win32Exception(error);
                    break;
                }
                if (message == expected && key == (UIntPtr)1 && process == (IntPtr)pid) return;
            }
            await Task.Delay(20, token);
        }
        // Windows does not guarantee delivery of these messages; absence is inconclusive and fails this probe.
        throw new IOException("No llegó la notificación nativa del límite para el PID esperado; evidencia insuficiente.");
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocationType, uint protection);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateIoCompletionPort(IntPtr file, IntPtr existing, UIntPtr key, uint threads);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetQueuedCompletionStatus(SafeFileHandle port, out uint bytes, out UIntPtr key, out IntPtr overlapped, uint milliseconds);
}
