using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using StarvingDisk.Models;
using StarvingDisk.Services;

internal static class ContainerRecoveryProcessProbe
{
    private sealed record State(int OwnerPid, int WorkerPid, string Staging, string ProfilePath, string ProfileName, string CodeRoot);
    internal static void Run(string[] args)
    {
        var basePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data"));
        if (args[0] == "--container-recovery-child")
        {
            if (args.Length != 2) throw new ArgumentException("Falta la carpeta aislada de la prueba.");
            var fixture = Path.GetFullPath(args[1]);
            if (Path.GetDirectoryName(fixture) != basePath || !Guid.TryParseExact(Path.GetFileName(fixture), "N", out _))
                throw new IOException("Carpeta de prueba no válida.");
            HoldAsync(fixture).GetAwaiter().GetResult();
            return;
        }
        var reportName = ProbeReportFile.NewName("container-recovery-probe", args);
        RunParentAsync(basePath, reportName).GetAwaiter().GetResult();
    }
    private static async Task HoldAsync(string fixture)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var sandbox = await PreviewAppContainer.CreateAsync(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe"), timeout.Token);
        using var job = new PreviewProcessJob();
        using var worker = PreviewContainerProcess.Start(sandbox, job, "--preview-worker");
        var ready = new byte[8];
        await worker.StandardOutput.BaseStream.ReadExactlyAsync(ready, timeout.Token).AsTask().WaitAsync(timeout.Token);
        if (BinaryPrimitives.ReadInt32LittleEndian(ready) != PreviewWorkerHost.ReadyMagic) throw new IOException("El trabajador no arrancó.");
        AtomicJsonFile.Write(Path.Combine(fixture, "state.json"), new State(Environment.ProcessId, worker.Id, sandbox.DirectoryPath, sandbox.ProfilePath, sandbox.Name, Path.GetDirectoryName(sandbox.CodeDirectory)!),
            keepBackup: false, maxBytes: 4096);
        // The parent kills this process with TerminateProcess. These using/finally blocks must not execute.
        // A bounded normal exit is still available if the test driver itself disappears.
        await Task.Delay(TimeSpan.FromSeconds(30));
    }
    private static async Task RunParentAsync(string basePath, string reportName)
    {
        var reportPath = Path.Combine(basePath, reportName);
        if (File.Exists(reportPath)) throw new IOException("El informe de esta ejecución ya existe; se conserva sin reemplazarlo.");
        var fixture = Path.GetFullPath(Path.Combine(basePath, Guid.NewGuid().ToString("N")));
        if (Path.GetDirectoryName(fixture) != basePath) throw new IOException("La prueba salió de su directorio.");
        Directory.CreateDirectory(fixture);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var owner = new Process { StartInfo = PreviewWorkerProcess.CreateStartInfo(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.UiPreview.exe")) };
        owner.StartInfo.ArgumentList.Add("--container-recovery-child"); owner.StartInfo.ArgumentList.Add(fixture);
        State? state = null;
        try
        {
            owner.Start(); owner.StandardInput.Close();
            var output = owner.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = owner.StandardError.ReadToEndAsync(timeout.Token);
            var path = Path.Combine(fixture, "state.json");
            while (!File.Exists(path))
            {
                if (owner.HasExited) throw new IOException("El propietario salió antes de preparar la prueba: " + await errors);
                await Task.Delay(30, timeout.Token);
            }
            state = JsonSerializer.Deserialize<State>(await File.ReadAllTextAsync(path, timeout.Token)) ?? throw new IOException("Estado vacío.");
            if (state.OwnerPid != owner.Id || Path.GetDirectoryName(state.Staging) != PreviewContainerRecovery.DefaultRoot ||
                Path.GetDirectoryName(state.CodeRoot) != PreviewContainerRecovery.DefaultRoot ||
                !Guid.TryParseExact(Path.GetFileName(state.CodeRoot), "N", out _) ||
                state.ProfileName != PreviewContainerRecovery.ProfilePrefix + Path.GetFileName(state.Staging)) throw new IOException("Estado de prueba no válido.");
            var live = new PreviewContainerRecovery().Recover();
            if (!Directory.Exists(state.Staging) || !Directory.Exists(state.CodeRoot) || !Directory.Exists(state.ProfilePath) ||
                !live.Items.Any(i => i.Id == Path.GetFileName(state.CodeRoot) && i.Status == "busy") ||
                !live.Items.Any(i => i.Id == Path.GetFileName(state.Staging) && i.Status == "busy"))
                throw new IOException("La recuperación no preservó al propietario activo.");
            using (var worker = Process.GetProcessById(state.WorkerPid))
            {
                if (worker.HasExited) throw new IOException("El trabajador salió antes de terminar a su propietario.");
                owner.Kill(); // Kill ONLY the owner; KILL_ON_JOB_CLOSE must terminate the worker.
                await owner.WaitForExitAsync(timeout.Token);
                await worker.WaitForExitAsync(timeout.Token);
            }
            var recovered = await PreviewContainerRecovery.Startup.WaitAsync(timeout.Token);
            if (Directory.Exists(state.Staging) || Directory.Exists(state.CodeRoot) || Directory.Exists(state.ProfilePath) ||
                !recovered.Items.Any(i => i.Id == Path.GetFileName(state.CodeRoot) && i.Status == "recovered") ||
                !recovered.Items.Any(i => i.Id == Path.GetFileName(state.Staging) && i.Status == "recovered"))
                throw new IOException("El siguiente inicio no retiró perfil y código abandonados.");
            var imagePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "StarvingDisk", "Assets", "app-256.png"));
            var bytes = await File.ReadAllBytesAsync(imagePath, timeout.Token);
            var input = PreviewImageInput.Prepare(bytes, ".png", new(), timeout.Token);
            var preview = await PreviewWorkerProcess.DecodeAsync(input, bytes.Length, ".png", 32, timeout.Token);
            if (preview.Kind != FilePreviewKind.Image || preview.Image is not { IsFrozen: true }) throw new IOException("La siguiente miniatura no funciona tras recuperar.");
            AtomicJsonFile.Write(reportPath, new
            { ActivePreserved = true, OwnerTerminatedAbruptly = true, WorkerEndedWithJob = true, ProfileRemoved = true,
                CodeRemoved = true, NextImageDecoded = true, Recovery = recovered }, keepBackup: false, maxBytes: 64 * 1024);
            Console.WriteLine("Recuperación AppContainer: activo preservado, propietario terminado sin finally, trabajador finalizado por Job, perfil/código retirados y siguiente miniatura válida.");
            Console.WriteLine("Informe: " + reportPath);
            await Task.WhenAll(output, errors);
        }
        finally
        {
            try { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); } }
            finally
            {
                // In a failed probe, leave a valid abandoned receipt rather than deleting an unverified profile.
                if (state is not null) new PreviewContainerRecovery().Recover();
                if (Path.GetDirectoryName(fixture) != basePath) throw new IOException("Limpieza fuera de la carpeta de prueba.");
                Directory.Delete(fixture, recursive: true);
            }
        }
    }
}
