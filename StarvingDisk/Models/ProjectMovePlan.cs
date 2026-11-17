namespace StarvingDisk.Models;

public enum ProjectPlanState { Ready, Running, Completed, Partial, Failed, Cancelled }

public sealed class ProjectMovePlan
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public Guid? PreviousPlanId { get; init; }
    public required ProjectDefinition Project { get; init; }
    public List<ProjectMoveEntry> Moves { get; init; } = [];
    public List<string> Skipped { get; init; } = [];
    public ProjectPlanState State { get; set; }
    public string? Error { get; set; }
    public string? RecordPath { get; set; }
    public int MovedCount => Moves.Count(m => m.Completed);
}

public sealed class ProjectMoveEntry
{
    public required FileItem File { get; init; }
    public required string DestinationPath { get; init; }
    public bool Completed { get; set; }
    public string StatusText => Completed ? "Registrado como movido" : "Pendiente en el registro";
}

public sealed record SavedProjectPlan(Guid Id, DateTime CreatedUtc, Guid ProjectId, string ProjectName,
    ProjectPlanState State, int MovedCount, int TotalCount, Guid? PreviousPlanId = null)
{
    public bool CanPrepare => State != ProjectPlanState.Completed && TotalCount > MovedCount;
    public string StateText => State switch
    {
        ProjectPlanState.Ready => "Pendiente",
        ProjectPlanState.Running => "En ejecución o interrumpido",
        ProjectPlanState.Completed => "Completado",
        ProjectPlanState.Partial => "Parcial",
        ProjectPlanState.Failed => "Fallido",
        _ => "Cancelado"
    };
    public string DisplayName => $"{CreatedUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss} · {(PreviousPlanId is null ? "Plan" : "Continuación")} · {ProjectName} · {StateText} · {MovedCount}/{TotalCount} movidos";
}

public sealed record SavedProjectPlans(IReadOnlyList<SavedProjectPlan> Plans, IReadOnlyList<string> Issues, bool IsPartial);
