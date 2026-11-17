using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using StarvingDisk.Models;
using StarvingDisk.Services;

internal static class FatalFailureProcessProbe
{
    private const string Payload = "SYNTHETIC_PRIVATE_PAYLOAD";
    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    private sealed record Outcome(string Mode, int ExitCode, FailureOrigin Origin, bool WorkBlocked,
        bool JournalPreserved, bool LocationsPreserved, bool NoRawExceptionPayload, bool FinallySkipped);

    internal static void Run(string[] args)
    {
        var basePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data"));
        if (args[0] == "--fatal-failure-child")
        {
            if (args.Length != 3) throw new ArgumentException("Faltan carpeta aislada y modo.");
            var fixture = Path.GetFullPath(args[1]);
            if (Path.GetDirectoryName(fixture) != basePath || !Guid.TryParseExact(Path.GetFileName(fixture), "N", out _) ||
                args[2] is not ("Dispatcher" or "Background" or "Startup" or "WindowsForms")) throw new IOException("Carpeta o modo no válidos.");
            RunChild(Path.Combine(fixture, args[2]), args[2]);
            return;
        }
        RunParentAsync(basePath, ProbeReportFile.NewName("fatal-failure-probe", args)).GetAwaiter().GetResult();
    }
    private static FileActionService Actions(string root) => new(new SettingsStore(Path.Combine(root, "settings.json")),
        new FilePreferenceStore(Path.Combine(root, "preferences.json")), new ProjectStore(Path.Combine(root, "projects.json")));
    private static void RunChild(string root, string mode)
    {
        var store = new LocalFailureStore(Path.Combine(root, "diagnostics"));
        var handler = new FatalFailureHandler(store.TryCapture, message =>
        {
            // No real dialog: verify the production message and gate, then terminate this owned child.
            File.WriteAllText(Path.Combine(root, "notice.txt"), message);
            var blocked = false;
            try { Actions(root).MoveFile(Path.Combine(root, "new-work.txt"), Path.Combine(root, "new-target")); }
            catch (InvalidOperationException) { blocked = true; }
            if (blocked) File.WriteAllText(Path.Combine(root, "work-blocked.txt"), "blocked");
        }, Environment.Exit, ApplicationWorkGate.Process.Halt);
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        using var boundary = new ApplicationFailureBoundary(app, handler);
        var error = new IOException(Payload + " " + root, new Exception(Payload + " inner"));
        error.Data["private"] = Payload;
        try
        {
            if (mode == "Startup") handler.Handle(error, FailureOrigin.Startup);
            else
            {
                app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (mode == "WindowsForms") System.Windows.Forms.Application.OnThreadException(error);
                    else if (mode == "Background") new Thread(() => throw error).Start();
                    else throw error;
                }), DispatcherPriority.Normal);
                app.Run();
            }
            File.WriteAllText(Path.Combine(root, "continued.txt"), "The failed session continued.");
        }
        finally { File.WriteAllText(Path.Combine(root, "finally.txt"), "Normal cleanup ran."); }
    }
    private static async Task RunParentAsync(string basePath, string reportName)
    {
        Directory.CreateDirectory(basePath);
        var reportPath = Path.Combine(basePath, reportName);
        if (File.Exists(reportPath)) throw new IOException("Ya existe el informe de esta prueba.");
        var fixture = Path.GetFullPath(Path.Combine(basePath, Guid.NewGuid().ToString("N")));
        if (Path.GetDirectoryName(fixture) != basePath) throw new IOException("La prueba salió de su directorio.");
        Directory.CreateDirectory(fixture);
        var outcomes = new List<Outcome>();
        var childrenStopped = true;
        try
        {
            foreach (var mode in new[] { "Dispatcher", "Background", "Startup", "WindowsForms" })
            {
                var root = Path.Combine(fixture, mode); Directory.CreateDirectory(root);
                new SettingsStore(Path.Combine(root, "settings.json")).Save(new AppSettings { ProtectRecentDays = 0, Rules = [] });
                var source = Path.Combine(root, "pending.txt"); var target = Path.Combine(root, "pending-target.txt");
                File.WriteAllText(source, "Owned fixture; preserve content.");
                File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddDays(-90));
                File.WriteAllText(Path.Combine(root, "new-work.txt"), "Must not move after fatal error.");
                File.SetLastWriteTimeUtc(Path.Combine(root, "new-work.txt"), DateTime.UtcNow.AddDays(-90));
                var info = new FileInfo(source); var actions = Actions(root);
                var pending = actions.Journal.Prepare(ActionType.Move, source, target,
                    new(info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc, new FileStorageInfoReader().Read(source, info.Length).Identity));
                if (mode == "Background") File.Move(source, target); // Simulated uncommitted result before the real fatal exception.
                var recordPath = Path.Combine(root, "operation-journal", pending.Id.ToString("N") + ".json");
                var recordBytes = File.ReadAllBytes(recordPath);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                using var child = new Process { StartInfo = PreviewWorkerProcess.CreateStartInfo(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.UiPreview.exe")) };
                child.StartInfo.ArgumentList.Add("--fatal-failure-child"); child.StartInfo.ArgumentList.Add(fixture); child.StartInfo.ArgumentList.Add(mode);
                var started = false;
                try
                {
                    started = child.Start();
                    if (!started) throw new IOException("No se pudo lanzar el subproceso de prueba.");
                    childrenStopped = false;
                    child.StandardInput.Close();
                    var output = child.StandardOutput.ReadToEndAsync(timeout.Token);
                    var errors = child.StandardError.ReadToEndAsync(timeout.Token);
                    await child.WaitForExitAsync(timeout.Token); childrenStopped = true; await output;
                    var stderr = await errors;
                    Require(child.ExitCode == 1, "El subproceso no terminó con el código fatal esperado.");
                    Require(!File.Exists(Path.Combine(root, "continued.txt")), "La sesión continuó después del fallo.");
                    var diagnosticPath = Directory.GetFiles(Path.Combine(root, "diagnostics"), "*.json").Single();
                    var json = File.ReadAllText(diagnosticPath);
                    var diagnostic = JsonSerializer.Deserialize<LocalFailureReport>(json, Options)!;
                    var origin = Enum.Parse<FailureOrigin>(mode);
                    var journalPreserved = recordBytes.SequenceEqual(File.ReadAllBytes(recordPath));
                    var locationsPreserved = File.Exists(source) == (mode != "Background") && File.Exists(target) == (mode == "Background") &&
                        File.ReadAllText(mode == "Background" ? target : source) == "Owned fixture; preserve content.";
                    var workBlocked = File.Exists(Path.Combine(root, "work-blocked.txt")) && File.Exists(Path.Combine(root, "new-work.txt")) &&
                        !Directory.Exists(Path.Combine(root, "new-target"));
                    var privatePayloadAbsent = !json.Contains(Payload) && !json.Contains(root) && !stderr.Contains(Payload) &&
                        !File.ReadAllText(Path.Combine(root, "notice.txt")).Contains(Payload);
                    var finallySkipped = !File.Exists(Path.Combine(root, "finally.txt"));
                    Require(diagnostic.Origin == origin && diagnostic.Kind == FailureKind.InputOutput && journalPreserved && locationsPreserved &&
                        workBlocked && privatePayloadAbsent && finallySkipped && new FileInfo(diagnosticPath).Length <= LocalFailureStore.MaxReportBytes,
                        "El cierre, diagnóstico privado, bloqueo o conservación del pendiente no se verificaron.");
                    Require(actions.Journal.Read(pending.Id).State == OperationJournalState.Prepared, "El cierre completó indebidamente el recibo.");
                    outcomes.Add(new(mode, child.ExitCode, diagnostic.Origin, workBlocked, journalPreserved, locationsPreserved, privatePayloadAbsent, finallySkipped));
                }
                finally
                {
                    if (started && !child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                    childrenStopped = true;
                }
            }
            AtomicJsonFile.Write(reportPath, new { Passed = true, NoVisibleWindows = true, Outcomes = outcomes }, keepBackup: false, maxBytes: 8192);
            Console.WriteLine("Fallos fatales: Dispatcher, hilo, arranque y Windows Forms terminan; nuevos cambios bloqueados, diagnóstico mínimo y pendientes intactos. Sin ventanas.");
        }
        finally
        {
            // Only the GUID fixture immediately beneath preview-data, validated and created above.
            if (childrenStopped) Directory.Delete(fixture, recursive: true);
        }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
