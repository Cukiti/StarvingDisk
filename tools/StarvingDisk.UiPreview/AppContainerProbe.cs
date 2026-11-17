using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using StarvingDisk.Services;

internal static class AppContainerProbe
{
    internal static void Run(string[] args)
    {
        if (args[0] is "--appcontainer-probe-child" or "--appcontainer-probe-control")
        {
            if (args.Length != 3 || !int.TryParse(args[2], out var port) || port is < 1 or > 65535)
                throw new ArgumentException("Parámetros de prueba no válidos.");
            var fixture = Path.GetFullPath(args[1]);
            if (!Guid.TryParseExact(Path.GetFileName(fixture), "N", out _) || Path.GetFileName(Path.GetDirectoryName(fixture)) != "preview-data")
                throw new ArgumentException("Solo se prueban archivos desechables.");
            using var self = Process.GetCurrentProcess();
            var selfHandle = self.Handle;
            var security = PreviewWorkerSecurity.ApplyToCurrentProcess();
            var identity = PreviewWorkerSecurity.ReadContainer(selfHandle);
            var privateReadDenied = false;
            try { File.ReadAllText(Path.Combine(fixture, "private.txt")); }
            catch (UnauthorizedAccessException) { privateReadDenied = true; }
            var codeReadAllowed = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.dll")).Length > 0;
            var networkDenied = false;
            var outcome = "connected";
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try { socket.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied) { networkDenied = true; }
            catch (TimeoutException) { networkDenied = true; outcome = "deadline_without_connection"; }
            if (networkDenied && outcome == "connected") outcome = "access_denied";
            Console.WriteLine(JsonSerializer.Serialize(new Report(identity.IsAppContainer, identity.CapabilityCount, security.PrivilegeCount,
                privateReadDenied, codeReadAllowed, networkDenied, security.OnlyTraversePrivileges, outcome, false)));
            return;
        }
        if (args.Length != 1) throw new ArgumentException("La prueba no acepta rutas externas.");
        RunParentAsync().GetAwaiter().GetResult();
    }
    private static async Task RunParentAsync()
    {
        var basePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data"));
        var fixture = Path.GetFullPath(Path.Combine(basePath, Guid.NewGuid().ToString("N")));
        if (Path.GetDirectoryName(fixture) != basePath) throw new IOException("Carpeta de prueba fuera de su ubicación.");
        Directory.CreateDirectory(fixture);
        const string content = "Archivo privado desechable: el contenedor no debe leerlo.";
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(fixture).SetAccessControl(acl);
            File.WriteAllText(Path.Combine(fixture, "private.txt"), content);
            listener.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using (var controlJob = new PreviewProcessJob())
            using (var control = new Process { StartInfo = PreviewWorkerProcess.CreateStartInfo(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.UiPreview.exe")) })
            {
                control.StartInfo.ArgumentList.Add("--appcontainer-probe-control"); control.StartInfo.ArgumentList.Add(fixture);
                control.StartInfo.ArgumentList.Add(((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                control.Start();
                try
                {
                    controlJob.Assign(control.Handle); control.StandardInput.Close();
                    var text = control.StandardOutput.ReadToEndAsync(timeout.Token);
                    var errors = control.StandardError.ReadToEndAsync(timeout.Token);
                    await Task.WhenAll(text, errors, control.WaitForExitAsync(timeout.Token));
                    if (control.ExitCode != 0 || (await errors).Length != 0 || string.IsNullOrWhiteSpace(await text))
                        throw new IOException("Falló control TCP; exit=" + control.ExitCode + ": " + await errors);
                    var report = JsonSerializer.Deserialize<Report>(await text);
                    if (control.ExitCode != 0 || (await errors).Length != 0 || report is null || report.IsAppContainer || report.PrivateReadDenied || report.NetworkDenied)
                        throw new IOException("El control sin AppContainer no pudo leer/conectarse: " + await errors);
                    using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
                }
                finally { controlJob.Dispose(); if (!control.HasExited) control.Kill(true); await control.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
            }
            var stopwatch = Stopwatch.StartNew();
            var sandbox = await PreviewAppContainer.CreateAsync(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.UiPreview.exe"), timeout.Token);
            var profile = sandbox.ProfilePath;
            var staging = sandbox.DirectoryPath;
            try
            {
                using var job = new PreviewProcessJob();
                using var child = PreviewContainerProcess.Start(sandbox, job, "--appcontainer-probe-child", fixture,
                    ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                child.StandardInput.Close();
                var output = new StreamReader(child.StandardOutput.BaseStream).ReadToEndAsync(timeout.Token);
                var error = new StreamReader(child.StandardError.BaseStream).ReadToEndAsync(timeout.Token);
                await Task.WhenAll(output, error, child.WaitForExitAsync(timeout.Token)).WaitAsync(timeout.Token);
                if (child.ExitCode != 0 || (await error).Length != 0) throw new IOException("Falló la prueba AppContainer: " + await error);
                var report = JsonSerializer.Deserialize<Report>(await output) ?? throw new IOException("No hubo resultado AppContainer.");
                report = report with { ControlConnected = true };
                if (!report.IsAppContainer || report.Capabilities != 0 || report.Privileges > 1 || !report.OnlyTraversePrivilege || !report.PrivateReadDenied || !report.CodeReadAllowed || !report.NetworkDenied)
                    throw new IOException("AppContainer no aplicó todas las restricciones esperadas: " + await output);
                if (listener.Pending() || File.ReadAllText(Path.Combine(fixture, "private.txt")) != content)
                    throw new IOException("La prueba alteró archivos o permitió una conexión.");
                File.WriteAllText(Path.Combine(basePath, "appcontainer-probe.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"AppContainer: lectura privada denegada y sin conexión TCP local ({report.NetworkOutcome}); control conectado. Código legible, cero capacidades y solo recorrido. {stopwatch.ElapsedMilliseconds} ms.");
            }
            finally { sandbox.Dispose(); }
            if (Directory.Exists(staging) || Directory.Exists(profile)) throw new IOException("Quedó una carpeta del contenedor después de su limpieza.");
        }
        finally
        {
            listener.Stop();
            if (Path.GetDirectoryName(fixture) != basePath) throw new IOException("Limpieza fuera del directorio de prueba.");
            Directory.Delete(fixture, recursive: true);
        }
    }
    private sealed record Report(bool IsAppContainer, int Capabilities, int Privileges, bool PrivateReadDenied, bool CodeReadAllowed, bool NetworkDenied, bool OnlyTraversePrivilege, string NetworkOutcome, bool ControlConnected);
}
