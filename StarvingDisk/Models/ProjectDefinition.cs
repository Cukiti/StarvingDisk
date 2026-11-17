namespace StarvingDisk.Models;

public enum ProjectKind { Universidad, YouTube, Familia, Personal }

public sealed record ProjectDefinition(Guid Id, string Name, ProjectKind Kind, string DestinationRoot)
{
    public string DisplayName => $"{Kind} · {Name}";
}

public sealed class ProjectCatalog
{
    public List<ProjectDefinition> Projects { get; set; } = [];
    public Dictionary<string, Guid> Assignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
