using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class DiskMapViewModel : ObservableObject, IDisposable
{
    public IFilePreviewService PreviewService { get; }
    public FilePreviewViewModel Preview { get; }
    public DiskMapViewModel() : this(new FilePreviewService()) { }
    public DiskMapViewModel(IFilePreviewService previewService)
    { PreviewService = previewService; Preview = new(previewService); }
    private IReadOnlyList<FileItemViewModel>? _source;
    private int _sourceCount = -1;
    private string? _rootPath;
    private Dictionary<string, FileItemViewModel> _files = new(StringComparer.OrdinalIgnoreCase);
    public ObservableCollection<DiskMapNode> Breadcrumbs { get; } = [];
    [ObservableProperty] private DiskMapNode? _current;
    [ObservableProperty] private DiskMapNode? _selectedNode;
    [ObservableProperty] private FileItemViewModel? _selectedFile;
    [ObservableProperty] private IReadOnlyList<DiskMapNode> _nodes = [];
    [ObservableProperty] private bool _isListMode;
    [ObservableProperty] private string _coverage = "Analiza una carpeta para crear el mapa";
    [ObservableProperty] private string _coverageDetails = "El mapa usa únicamente los archivos del último análisis.";
    public bool HasData => Current?.Children.Count > 0;
    public bool HasSelectedFile => SelectedFile is not null;
    public bool ShowMap => HasData && !IsListMode && Current?.Bytes > 0;
    public bool ShowList => HasData && !ShowMap;
    public string CurrentPath => Current?.FullPath ?? "Sin análisis";
    public string CurrentSize => ClassificationService.FormatBytes(Current?.Bytes ?? 0);
    public string CurrentCount => Current?.FileCount == 1 ? "1 archivo analizado" : $"{Current?.FileCount ?? 0:N0} archivos analizados";
    public string ListLabel => $"Lista ({Nodes.Count})";
    public bool CanGoBack => Breadcrumbs.Count > 1;

    public void Reload(IReadOnlyList<FileItemViewModel> files, string rootPath, ScanResult? result)
    {
        Coverage = result is null ? "Sin análisis" : result.IsPartial ? "Cobertura parcial" : result.IncludesSubfolders ? "Inventario con subcarpetas" : "Solo primer nivel";
        CoverageDetails = result is null ? "Elige una carpeta y pulsa Analizar." : result.IncludesSubfolders
            ? "Tamaños de archivos analizados, no ocupación completa del disco. Puedes revisar acciones para los archivos elegibles." + (result.IsPartial ? " Hay rutas omitidas; consulta Cobertura y detalles en Resumen." : "")
            : "Solo contiene archivos del primer nivel. Activa Subcarpetas y vuelve a analizar para explorar carpetas internas." + (result.IsPartial ? " Hay rutas omitidas; consulta Cobertura y detalles en Resumen." : "");
        CoverageDetails += " Mapa de tamaño lógico: cuenta una vez cada identidad conocida. Las otras rutas siguen en Lista, con área cero; el tamaño compartido se atribuye a la primera ruta del inventario, no a un propietario exclusivo.";
        var unidentified = files.Count(f => f.Model.StorageInfo?.Identity is null);
        if (unidentified > 0) CoverageDetails += $" {unidentified} rutas sin identidad: podrían repetir contenido compartido.";
        if (ReferenceEquals(files, _source) && files.Count == _sourceCount && string.Equals(rootPath, _rootPath, StringComparison.OrdinalIgnoreCase)) return;
        var previousPaths = Breadcrumbs.Where(n => !n.IsGroup).Select(n => n.FullPath).ToArray();
        var selectedPath = SelectedFile?.FullPath;
        _source = files; _sourceCount = files.Count; _rootPath = rootPath;
        _files = files.GroupBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        Breadcrumbs.Clear();
        var root = DiskMapService.Build(rootPath, files.Select(f => f.Model));
        Breadcrumbs.Add(root);
        var node = root;
        foreach (var path in previousPaths.Skip(1))
        {
            var child = node.Children.FirstOrDefault(n => n.IsFolder && string.Equals(n.FullPath, path, StringComparison.OrdinalIgnoreCase));
            if (child is null) break;
            Breadcrumbs.Add(child); node = child;
        }
        SetCurrent(node);
        if (selectedPath is not null)
        {
            var selected = node.Children.FirstOrDefault(n => !n.IsFolder && string.Equals(n.FullPath, selectedPath, StringComparison.OrdinalIgnoreCase));
            if (selected is not null) Activate(selected);
        }
    }

    [RelayCommand]
    private void Activate(DiskMapNode? node)
    {
        if (node is null) return;
        if (node.IsFolder)
        {
            Breadcrumbs.Add(node); SetCurrent(node);
        }
        else
        {
            SelectedNode = node;
            SelectedFile = _files.GetValueOrDefault(node.FullPath);
        }
    }

    public bool TryNavigateTo(string path)
    {
        if (Breadcrumbs.Count == 0 || !System.IO.Path.IsPathFullyQualified(path)) return false;
        string full;
        try { full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or NotSupportedException) { return false; }
        var root = Breadcrumbs[0];
        var trail = new List<DiskMapNode> { root };
        var target = root;
        if (!string.Equals(full, root.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            var prefix = System.IO.Path.EndsInDirectorySeparator(root.FullPath) ? root.FullPath : root.FullPath + System.IO.Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            var parts = System.IO.Path.GetRelativePath(root.FullPath, full).Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            foreach (var part in parts)
            {
                if (!target.IsFolder || part is "." or ".." or "") return false;
                var next = target.Children.FirstOrDefault(n => !n.IsGroup && string.Equals(n.Name, part, StringComparison.OrdinalIgnoreCase));
                if (next is null) return false;
                target = next;
                if (target.IsFolder) trail.Add(target);
            }
        }
        Breadcrumbs.Clear();
        foreach (var folder in trail) Breadcrumbs.Add(folder);
        SetCurrent(trail[^1], target.IsFolder ? null : target);
        if (!target.IsFolder)
        {
            // Keep an explicitly requested file visible without drilling through hundreds of virtual groups.
            IsListMode = true;
            Activate(target);
        }
        return true;
    }

    [RelayCommand]
    private void GoBack()
    {
        if (!CanGoBack) return;
        Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);
        SetCurrent(Breadcrumbs[^1]);
    }

    [RelayCommand]
    private void GoToCrumb(DiskMapNode? node)
    {
        if (node is null || !Breadcrumbs.Contains(node)) return;
        while (!ReferenceEquals(Breadcrumbs[^1], node)) Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);
        SetCurrent(node);
    }

    private void SetCurrent(DiskMapNode node, DiskMapNode? include = null)
    {
        Current = node;
        SelectedNode = null; SelectedFile = null;
        Nodes = DiskMapService.GetPage(node, include: include);
        foreach (var name in new[] { nameof(HasData), nameof(ShowMap), nameof(ShowList), nameof(CurrentPath), nameof(CurrentSize), nameof(CurrentCount), nameof(CanGoBack), nameof(ListLabel) }) OnPropertyChanged(name);
    }
    partial void OnSelectedFileChanged(FileItemViewModel? value)
    {
        Preview.Select(value?.Model);
        OnPropertyChanged(nameof(HasSelectedFile));
    }
    partial void OnIsListModeChanged(bool value) { OnPropertyChanged(nameof(ShowMap)); OnPropertyChanged(nameof(ShowList)); }
    public void Dispose() { Preview.Dispose(); if (PreviewService is IDisposable disposable) disposable.Dispose(); }
}
