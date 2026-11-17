using System.Diagnostics;
using System.IO;
using System.Text.Json;
using StarvingDisk.Services;

internal static class SecurityProcessProbe
{
    private const string Original = "Datos desechables: deben permanecer intactos.";
    internal static void Run(string[] args)
    {
        var basePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data"));
        if (args[0] == "--security-probe-child")
        {
            if (args.Length != 2) throw new ArgumentException("La prueba requiere su carpeta aislada.");
            var path = Path.GetFullPath(args[1]);
            if (!path.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact(Path.GetFileName(path), "N", out _) || Path.GetDirectoryName(path) != basePath)
                throw new InvalidOperationException("La carpeta de seguridad salió de su ubicación prevista.");
            var security = PreviewWorkerSecurity.ApplyToCurrentProcess();
            var readAllowed = File.ReadAllText(Path.Combine(path, "read.txt")) == Original;
            var overwriteDenied = Denied(() => File.WriteAllText(Path.Combine(path, "overwrite.txt"), "no debe escribirse"));
            var deleteDenied = Denied(() => File.Delete(Path.Combine(path, "delete.txt")));
            var createDenied = Denied(() => File.WriteAllText(Path.Combine(path, "created.txt"), "no debe crearse"));
            var report = new Report(security.Integrity, security.PrivilegeCount, readAllowed, overwriteDenied, deleteDenied, createDenied);
            Console.WriteLine(JsonSerializer.Serialize(report));
            return;
        }
        if (args.Length != 1) throw new ArgumentException("La prueba de seguridad no admite rutas externas.");
        RunParentAsync(basePath).GetAwaiter().GetResult();
    }
    private static bool Denied(Action operation)
    {
        try { operation(); return false; }
        catch (UnauthorizedAccessException) { return true; }
    }
    private static async Task RunParentAsync(string basePath)
    {
        using var parent = Process.GetCurrentProcess();
        var before = PreviewWorkerSecurity.Read(parent.Handle);
        if (before.Integrity <= PreviewWorkerSecurity.LowIntegrity)
            throw new InvalidOperationException("La prueba necesita un padre de integridad media o superior.");
        var path = Path.GetFullPath(Path.Combine(basePath, Guid.NewGuid().ToString("N")));
        if (Path.GetDirectoryName(path) != basePath) throw new InvalidOperationException("Carpeta no válida.");
        Directory.CreateDirectory(path);
        try
        {
            foreach (var file in new[] { "read.txt", "overwrite.txt", "delete.txt" }) File.WriteAllText(Path.Combine(path, file), Original);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var job = new PreviewProcessJob();
            using var child = new Process { StartInfo = PreviewWorkerProcess.CreateStartInfo(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.UiPreview.exe")) };
            child.StartInfo.ArgumentList.Add("--security-probe-child");
            child.StartInfo.ArgumentList.Add(path);
            child.Start();
            try
            {
                job.Assign(child.Handle);
                child.StandardInput.Close();
                var output = child.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = child.StandardError.ReadToEndAsync(timeout.Token);
                await Task.WhenAll(output, errors, child.WaitForExitAsync(timeout.Token));
                if (child.ExitCode != 0 || (await errors).Length != 0) throw new InvalidOperationException("Falló el proceso de prueba de permisos: " + await errors);
                var report = JsonSerializer.Deserialize<Report>(await output) ?? throw new InvalidOperationException("No se obtuvo la prueba de permisos.");
                if (report.Integrity > PreviewWorkerSecurity.LowIntegrity || report.Privileges != 0 || !report.ReadAllowed ||
                    !report.OverwriteDenied || !report.DeleteDenied || !report.CreateDenied)
                    throw new InvalidOperationException("Windows no bloqueó las escrituras esperadas.");
                foreach (var file in new[] { "read.txt", "overwrite.txt", "delete.txt" })
                    if (File.ReadAllText(Path.Combine(path, file)) != Original) throw new InvalidOperationException("La prueba alteró su archivo desechable.");
                if (File.Exists(Path.Combine(path, "created.txt")) || PreviewWorkerSecurity.Read(parent.Handle) != before)
                    throw new InvalidOperationException("La prueba cambió un estado inesperado.");
                File.WriteAllText(Path.Combine(basePath, "security-probe.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("Permisos: integridad baja, cero privilegios, escritura/borrado/creación denegados y padre intacto. Lectura todavía permitida. Sin ventanas.");
            }
            finally
            {
                job.Dispose();
                if (!child.HasExited) child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            }
        }
        finally
        {
            // Absolute GUID target, directly under the expected base and owned by this invocation.
            if (Path.GetDirectoryName(path) != basePath) throw new InvalidOperationException("Limpieza fuera del directorio previsto.");
            Directory.Delete(path, recursive: true);
        }
    }
    private sealed record Report(uint Integrity, int Privileges, bool ReadAllowed, bool OverwriteDenied, bool DeleteDenied, bool CreateDenied);
}
