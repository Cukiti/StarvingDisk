using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class ProjectPlanService(FileActionService actions, ProjectStore projects, string? planDirectory = null)
{
    private readonly FileActionService _actions = actions;
    private readonly ProjectStore _projects = projects;
    private readonly string _directory = Path.GetFullPath(planDirectory ?? Path.Combine(AppDataPaths.DirectoryPath, "project-plans"));
    private static readonly HashSet<string> DependentExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".sln", ".slnx", ".csproj", ".prproj", ".aep", ".blend", ".drp", ".veg", ".db", ".sqlite", ".pst", ".ost" };

    public ProjectMovePlan Build(ProjectDefinition project, IEnumerable<FileItem> files, Guid? previousPlanId = null,
        IEnumerable<string>? additionalSkipped = null, CancellationToken token = default)
    {
        new ProtectionService().EnsurePathAllowed(project.DestinationRoot);
        var plan = new ProjectMovePlan { Project = project, PreviousPlanId = previousPlanId };
        if (additionalSkipped is not null) plan.Skipped.AddRange(additionalSkipped);
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.DistinctBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            string? reason = file.ProjectId != project.Id ? "no pertenece a este proyecto"
                : file.IsProtected ? "protegido"
                : file.UserDecision == FileDecision.ReviewLater ? "pendiente de revisión por tu decisión"
                : file.IsInventoryOnly ? "inventario de solo lectura; analiza su carpeta primero"
                : DependentExtensions.Contains(Path.GetExtension(file.FullPath)) ? "archivo de proyecto o datos vinculados; conservar ubicación"
                : null;
            var target = Path.GetFullPath(Path.Combine(project.DestinationRoot, Path.GetFileName(file.FullPath)));
            if (reason is null && (string.Equals(target, file.FullPath, StringComparison.OrdinalIgnoreCase) ||
                File.Exists(target) || Directory.Exists(target) || !destinations.Add(target)))
                reason = "ya está en destino o existe un conflicto de nombre";
            if (reason is not null) { plan.Skipped.Add($"{file.FullPath}: {reason}"); continue; }
            // Copia independiente del modelo que muestra la interfaz.
            var snapshot = JsonSerializer.Deserialize<FileItem>(JsonSerializer.Serialize(file))!;
            plan.Moves.Add(new ProjectMoveEntry { File = snapshot, DestinationPath = target });
        }
        token.ThrowIfCancellationRequested();
        Save(plan);
        return plan;
    }

    public void Execute(ProjectMovePlan plan, CancellationToken token = default, IProgress<string>? progress = null)
    {
        if (plan.State != ProjectPlanState.Ready) throw new InvalidOperationException("Este plan ya fue procesado. Prepara uno nuevo.");
        ValidateRecord(plan, plan.Id);
        using var executionLock = AcquireExecutionLock(plan.Id);
        var saved = Load(plan.Id);
        if (saved.State != ProjectPlanState.Ready)
            throw new InvalidOperationException("El registro ya no está pendiente. Actualiza la lista y prepara un nuevo plan.");
        try
        {
            var catalog = _projects.Load();
            var current = catalog.Projects.SingleOrDefault(p => p.Id == plan.Project.Id);
            if (current != plan.Project) throw new InvalidOperationException("El proyecto cambió. Prepara un nuevo plan.");
            if (plan.Moves.Count == 0) throw new InvalidOperationException("El plan no contiene movimientos.");
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var root = Path.GetFullPath(plan.Project.DestinationRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var entry in plan.Moves)
            {
                token.ThrowIfCancellationRequested();
                if (entry.File.ProjectId != current.Id ||
                    catalog.Assignments.GetValueOrDefault(Path.GetFullPath(entry.File.FullPath)) != current.Id ||
                    DependentExtensions.Contains(Path.GetExtension(entry.File.FullPath)))
                    throw new InvalidOperationException("La pertenencia al proyecto cambió o el archivo requiere conservar su ubicación.");
                if (catalog.Assignments.TryGetValue(Path.GetFullPath(entry.DestinationPath), out var targetProject) && targetProject != current.Id)
                    throw new InvalidOperationException("La ruta de destino pertenece a otro proyecto.");
                if (!Path.GetFullPath(entry.DestinationPath).StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Path.GetFileName(entry.DestinationPath), Path.GetFileName(entry.File.FullPath), StringComparison.OrdinalIgnoreCase) ||
                    !targets.Add(Path.GetFullPath(entry.DestinationPath)))
                    throw new InvalidOperationException("Destino fuera del proyecto o nombre alterado.");
                _actions.ValidatePlannedMove(entry.File, entry.DestinationPath);
            }
            token.ThrowIfCancellationRequested();
            plan.State = ProjectPlanState.Running;
            Save(plan);
            foreach (var entry in plan.Moves)
            {
                token.ThrowIfCancellationRequested();
                var latestCatalog = _projects.Load();
                if (latestCatalog.Projects.SingleOrDefault(p => p.Id == plan.Project.Id) != plan.Project ||
                    latestCatalog.Assignments.GetValueOrDefault(Path.GetFullPath(entry.File.FullPath)) != plan.Project.Id ||
                    (latestCatalog.Assignments.TryGetValue(Path.GetFullPath(entry.DestinationPath), out var latestTarget) && latestTarget != plan.Project.Id))
                    throw new InvalidOperationException("El proyecto o sus asignaciones cambiaron durante la operación.");
                _actions.MovePlannedFile(entry.File, entry.DestinationPath);
                entry.Completed = true;
                Save(plan);
                progress?.Report($"{plan.MovedCount} de {plan.Moves.Count} archivos organizados");
            }
            plan.State = ProjectPlanState.Completed;
            Save(plan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            plan.State = plan.MovedCount > 0 ? ProjectPlanState.Partial
                : ex is OperationCanceledException ? ProjectPlanState.Cancelled : ProjectPlanState.Failed;
            plan.Error = ex.Message;
            try { Save(plan); }
            catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
            { plan.Error += $" · No se pudo actualizar el registro: {saveError.Message}"; }
            throw;
        }
    }

    private void Save(ProjectMovePlan plan)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, plan.Id.ToString("N") + ".json");
        plan.RecordPath = path;
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
