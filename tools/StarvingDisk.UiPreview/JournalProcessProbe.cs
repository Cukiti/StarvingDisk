using System.IO;
using System.Text.Json;
using StarvingDisk.Models;
using StarvingDisk.Services;

internal static class JournalProcessProbe
{
    private const string Content = "Archivo aislado para comprobar recuperación en procesos separados.";
    public static void Run(string[] args)
    {
        if (args.Length != 3) throw new ArgumentException("Se requieren fase y carpeta aislada.");
        var basePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data"));
        var root = Path.GetFullPath(args[2]);
        if (!root.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(root), basePath, StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(Path.GetFileName(root), "N", out _))
            throw new InvalidOperationException("La prueba debe usar una carpeta GUID directamente dentro de preview-data.");
        if (args[1] == "prepare")
        {
            if (Directory.Exists(root) || File.Exists(root)) throw new IOException("La carpeta de prueba ya existe; no se sobrescribirá.");
            Directory.CreateDirectory(root);
        }
        else if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Falta el directorio de la prueba anterior.");
        var settings = new SettingsStore(Path.Combine(root, "settings.json"));
        if (args[1] == "prepare") settings.Save(new AppSettings { ProtectRecentDays = 0 });
        var actions = new FileActionService(settings, new FilePreferenceStore(Path.Combine(root, "preferences.json")),
            new ProjectStore(Path.Combine(root, "projects.json")));
        var source = Path.Combine(root, "archivo.txt");
        var moved = Path.Combine(root, "destino", "archivo.txt");
        var idPath = Path.Combine(root, "operation-id.json");
        var planPath = Path.Combine(root, "reviewed-plan.json");
        switch (args[1])
        {
            case "prepare":
                File.WriteAllText(source, Content);
                File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddDays(-90));
                var entry = actions.MoveFile(source, Path.GetDirectoryName(moved)!);
                File.WriteAllText(idPath, JsonSerializer.Serialize(entry.JournalId!.Value));
                Require(!File.Exists(source) && File.Exists(moved), "El movimiento no se completó.");
                var pending = Path.Combine(root, "pending.txt");
                File.WriteAllText(pending, Content);
                File.SetLastWriteTimeUtc(pending, DateTime.UtcNow.AddDays(-90));
                var pendingInfo = new FileInfo(pending);
                var interrupted = actions.Journal.Prepare(ActionType.Move, pending, Path.Combine(root, "pending-moved.txt"),
                    new(pendingInfo.Length, pendingInfo.CreationTimeUtc, pendingInfo.LastWriteTimeUtc,
                        new FileStorageInfoReader().Read(pending, pendingInfo.Length).Identity));
                File.Move(pending, interrupted.PlannedPath); // Simulate stopping between native move and durable result.
                File.WriteAllText(Path.Combine(root, "pending-id.json"), JsonSerializer.Serialize(interrupted.Id));
                break;
            case "review":
                Require(actions.UndoCount == 0, "Se recuperó una pila de memoria que debería estar vacía.");
                var id = JsonSerializer.Deserialize<Guid>(File.ReadAllText(idPath));
                var plan = actions.ReviewRecovery(id);
                Require(!File.Exists(source) && File.Exists(moved), "La revisión modificó los archivos.");
                File.WriteAllText(planPath, JsonSerializer.Serialize(plan));
                CheckPending(actions, root);
                break;
            case "restore":
                Require(actions.UndoCount == 0, "La confirmación depende de una pila de otro proceso.");
                var reviewed = JsonSerializer.Deserialize<OperationRecoveryPlan>(File.ReadAllText(planPath))!;
                actions.RestoreReviewed(reviewed);
                Require(File.ReadAllText(source) == Content && !File.Exists(moved), "La restauración no conservó el contenido.");
                Require(actions.Journal.Read(reviewed.Id).State == OperationJournalState.Restored, "El diario no confirmó la restauración.");
                CheckPending(actions, root);
                break;
            default: throw new ArgumentException("Fase desconocida.");
        }
        Console.WriteLine($"Diario entre procesos: {args[1]} correcto, sin ventanas.");
    }
    private static void CheckPending(FileActionService actions, string root)
    {
        var id = JsonSerializer.Deserialize<Guid>(File.ReadAllText(Path.Combine(root, "pending-id.json")));
        var recordPath = Path.Combine(root, "operation-journal", id.ToString("N") + ".json");
        var bytes = File.ReadAllBytes(recordPath);
        var inspection = actions.InspectRecovery(id);
        Require(inspection.Original.State == RecoveryLocationState.Missing && inspection.Destination?.State == RecoveryLocationState.Compatible,
            "El diagnóstico entre procesos no identificó las ubicaciones del pendiente.");
        Require(bytes.SequenceEqual(File.ReadAllBytes(recordPath)) && actions.Journal.Read(id).State == OperationJournalState.Prepared,
            "El diagnóstico modificó el registro pendiente.");
        Require(!File.Exists(inspection.Original.Path) && File.ReadAllText(inspection.Destination!.Path) == Content,
            "El diagnóstico movió o modificó el archivo pendiente.");
        var blocked = false;
        try { actions.ReviewRecovery(id); }
        catch (InvalidOperationException) { blocked = true; }
        Require(blocked, "Un resultado sin recibo habilitó restauración.");
    }
    private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
}
