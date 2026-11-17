using System.IO;
using System.Text.Json;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ProjectStore
{
    private static readonly object Sync = new();
    private readonly string _filePath;
    public ProjectStore() : this(Path.Combine(AppDataPaths.DirectoryPath, "projects.json")) { }
    public ProjectStore(string path) => _filePath = Path.GetFullPath(path);

    public ProjectCatalog Load()
    {
        lock (Sync)
        {
            try
            {
                string json;
                try { json = File.ReadAllText(_filePath); }
                catch (FileNotFoundException) { return new(); }
                catch (DirectoryNotFoundException) { return new(); }
                var catalog = JsonSerializer.Deserialize<ProjectCatalog>(json) ?? throw new InvalidDataException("Catálogo vacío.");
                if (catalog.Projects is null || catalog.Assignments is null ||
                    catalog.Projects.Any(p => p is null || p.Id == Guid.Empty || string.IsNullOrWhiteSpace(p.Name) ||
                        !Enum.IsDefined(p.Kind) || !Path.IsPathFullyQualified(p.DestinationRoot)) ||
                    catalog.Projects.Select(p => p.Id).Distinct().Count() != catalog.Projects.Count)
                    throw new InvalidDataException("Catálogo de proyectos no válido.");
                var normalized = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                foreach (var (path, id) in catalog.Assignments)
                {
                    if (!Path.IsPathFullyQualified(path) || !catalog.Projects.Any(p => p.Id == id))
                        throw new InvalidDataException("Asignación de proyecto no válida.");
                    normalized.Add(Path.GetFullPath(path), id);
                }
                catalog.Assignments = normalized;
                return catalog;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException)
            {
                throw new InvalidOperationException("No se puede leer el catálogo de proyectos. Se conserva el archivo original.", ex);
            }
        }
    }

    public ProjectDefinition Create(string name, ProjectKind kind, string destinationRoot)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 80 || !Enum.IsDefined(kind))
            throw new ArgumentException("El nombre debe tener entre 1 y 80 caracteres.");
        new ProtectionService().EnsurePathAllowed(destinationRoot);
        lock (Sync)
        {
            var catalog = Load();
            if (catalog.Projects.Any(p => p.Kind == kind && p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Ya existe un proyecto con ese nombre y categoría.");
            var project = new ProjectDefinition(Guid.NewGuid(), name.Trim(), kind, Path.GetFullPath(destinationRoot));
            catalog.Projects.Add(project);
            Save(catalog);
            return project;
        }
    }

    public void Assign(IEnumerable<string> paths, Guid? projectId)
    {
        lock (Sync)
        {
            var catalog = Load();
            if (projectId is not null && !catalog.Projects.Any(p => p.Id == projectId))
                throw new InvalidOperationException("El proyecto ya no existe.");
            foreach (var path in paths)
            {
                if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("La ruta debe ser absoluta.");
                var full = Path.GetFullPath(path);
                if (projectId is null) catalog.Assignments.Remove(full); else catalog.Assignments[full] = projectId.Value;
            }
            Save(catalog);
        }
    }

    public void CopyAssignment(string source, string destination)
    {
        lock (Sync)
        {
            var catalog = Load();
            if (!catalog.Assignments.TryGetValue(Path.GetFullPath(source), out var id)) return;
            var target = Path.GetFullPath(destination);
            if (catalog.Assignments.TryGetValue(target, out var previous) && previous != id)
                throw new InvalidOperationException("La ruta de destino ya pertenece a otro proyecto.");
            catalog.Assignments[target] = id;
            Save(catalog);
        }
    }

    private void Save(ProjectCatalog catalog)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(catalog, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, _filePath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void Apply(IEnumerable<FileItem> files, ProjectCatalog catalog, CancellationToken token = default)
    {
        var projects = catalog.Projects.ToDictionary(p => p.Id);
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            file.ProjectId = null;
            file.ProjectName = null;
            if (!catalog.Assignments.TryGetValue(Path.GetFullPath(file.FullPath), out var id) || !projects.TryGetValue(id, out var project)) continue;
            file.ProjectId = id;
            file.ProjectName = project.DisplayName;
            if (file.IsProtected) continue;
            file.SuggestedAction = SuggestedAction.Review;
            file.IsSafeSuggestion = false;
            file.CustomDestination = null;
            file.Reason = $"Proyecto: {project.DisplayName} · organiza desde Proyectos";
        }
    }
}
