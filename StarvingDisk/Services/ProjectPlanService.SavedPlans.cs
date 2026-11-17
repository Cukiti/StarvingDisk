using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed partial class ProjectPlanService
{
    private const long MaxRecordBytes = 20 * 1024 * 1024;

    public ProjectMovePlan Load(Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("Identificador de plan no válido.");
        var path = Path.Combine(_directory, id.ToString("N") + ".json");
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxRecordBytes || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Registro demasiado grande o enlazado.");
            var plan = JsonSerializer.Deserialize<ProjectMovePlan>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Registro vacío.");
            ValidateRecord(plan, id);
            plan.RecordPath = path; // No utilizar la ruta incluida en el JSON.
            return plan;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            throw new InvalidOperationException($"No se puede abrir el plan {id:N}: {ex.Message}", ex);
        }
    }

    public SavedProjectPlans ListSaved(int limit = 50, Guid? projectId = null)
    {
        if (limit is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(limit));
        var plans = new List<SavedProjectPlan>();
        var issues = new List<string>();
        if (!Directory.Exists(_directory)) return new(plans, issues, false);
        var count = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(_directory, "*.json", SearchOption.TopDirectoryOnly))
            {
                if (++count > 200) break;
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id))
                { issues.Add($"{Path.GetFileName(path)}: nombre de registro no válido"); continue; }
                try
                {
                    var plan = Load(id);
                    if (projectId is null || plan.Project.Id == projectId)
                        plans.Add(new SavedProjectPlan(plan.Id, plan.CreatedUtc, plan.Project.Id,
                            plan.Project.DisplayName, plan.State, plan.MovedCount, plan.Moves.Count, plan.PreviousPlanId));
                }
                catch (InvalidOperationException ex) { issues.Add(ex.Message); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { issues.Add($"No se pudo completar la lectura: {ex.Message}"); }
        return new(plans.OrderByDescending(p => p.CreatedUtc).Take(limit).ToList(), issues,
            count > 200 || plans.Count > limit || issues.Count > 0);
    }

    public ProjectMovePlan RebuildPending(Guid id, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var previous = Load(id);
        if (previous.State == ProjectPlanState.Completed)
            throw new InvalidOperationException("El plan figura como completado. Analiza de nuevo si deseas preparar otra organización.");
        using var executionLock = AcquireExecutionLock(id);
        // Releer después de obtener el bloqueo por si otro proceso actualizó el plan.
        previous = Load(id);
        if (previous.State == ProjectPlanState.Completed)
            throw new InvalidOperationException("El plan se completó. Actualiza la lista.");
        var catalog = _projects.Load();
        var current = catalog.Projects.SingleOrDefault(p => p.Id == previous.Project.Id)
            ?? throw new InvalidOperationException("El proyecto ya no existe.");
        var files = new List<FileItem>();
        var skipped = new List<string>();
        foreach (var entry in previous.Moves)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Completed) { skipped.Add($"{entry.File.FullPath}: ya figura como movido; no se repite"); continue; }
            var target = Path.Combine(current.DestinationRoot, Path.GetFileName(entry.File.FullPath));
            try
            {
                if (catalog.Assignments.GetValueOrDefault(Path.GetFullPath(entry.File.FullPath)) != current.Id)
                    throw new InvalidOperationException("ya no pertenece al proyecto");
                // Conservar la instantánea original: cambios de contenido/fechas requieren otro análisis.
                _actions.ValidatePlannedMove(entry.File, target);
                files.Add(entry.File);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                var message = !File.Exists(entry.File.FullPath) && File.Exists(entry.DestinationPath)
                    ? $"Origen ausente y destino presente ({entry.DestinationPath}). No se infiere que el movimiento se completó: revisa ambas rutas manualmente."
                    : $"{ex.Message} Revisa o analiza de nuevo esta ubicación.";
                skipped.Add($"{entry.File.FullPath}: {message}");
            }
        }
        return Build(current, files, previous.Id, skipped, token);
    }

    private FileStream AcquireExecutionLock(Guid id)
    {
        Directory.CreateDirectory(_directory);
        try
        {
            return new FileStream(Path.Combine(_directory, id.ToString("N") + ".lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        { throw new InvalidOperationException("El plan está siendo utilizado por otra operación. Vuelve a intentarlo cuando termine.", ex); }
    }

    private static bool IsLocalAbsolute(string? path) => !string.IsNullOrWhiteSpace(path) &&
        Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && path.IndexOf(':', 2) < 0;

    private static void ValidateRecord(ProjectMovePlan plan, Guid expectedId)
    {
        if (plan.Id == Guid.Empty || plan.Id != expectedId || plan.Project is null || plan.Project.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(plan.Project.Name) || !Enum.IsDefined(plan.Project.Kind) || !Enum.IsDefined(plan.State) ||
            !IsLocalAbsolute(plan.Project.DestinationRoot) || plan.PreviousPlanId == plan.Id || plan.Moves is null || plan.Skipped is null ||
            plan.Moves.Count > 10_000 || plan.Skipped.Count > 50_000 || plan.CreatedUtc == default)
            throw new InvalidOperationException("El registro del plan no tiene un formato válido.");
        if (plan.State == ProjectPlanState.Completed && plan.Moves.Any(m => m is null || !m.Completed))
            throw new InvalidOperationException("El plan figura como completado pero contiene movimientos pendientes.");
        var root = Path.GetFullPath(plan.Project.DestinationRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in plan.Moves)
        {
            if (entry is null || entry.File is null || !IsLocalAbsolute(entry.File.FullPath) || !IsLocalAbsolute(entry.DestinationPath) ||
                entry.File.ProjectId != plan.Project.Id || entry.File.SizeBytes < 0 || entry.File.CreatedUtc == default || entry.File.ModifiedUtc == default ||
                !string.Equals(entry.File.Name, Path.GetFileName(entry.File.FullPath), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(entry.File.FullPath), Path.GetFileName(entry.DestinationPath), StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFullPath(entry.DestinationPath).StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                !targets.Add(Path.GetFullPath(entry.DestinationPath)) || !sources.Add(Path.GetFullPath(entry.File.FullPath)) ||
                (plan.State == ProjectPlanState.Ready && entry.Completed))
                throw new InvalidOperationException("El plan contiene rutas, instantáneas o estados incoherentes.");
        }
    }
}
