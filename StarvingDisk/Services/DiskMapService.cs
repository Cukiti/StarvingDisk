using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public static class DiskMapService
{
    public static DiskMapNode Build(string rootPath, IEnumerable<FileItem> files)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var tree = new DiskMapNode(Path.GetFileName(root) is { Length: > 0 } name ? name : root, root);
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var folders = new Dictionary<string, DiskMapNode>(StringComparer.OrdinalIgnoreCase) { [root] = tree };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identities = new HashSet<FileIdentity>();
        foreach (var file in files)
        {
            if (!Path.IsPathFullyQualified(file.FullPath) || file.SizeBytes < 0) continue;
            var path = Path.GetFullPath(file.FullPath);
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !seen.Add(path)) continue;
            var parts = Path.GetRelativePath(root, path).Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Any(p => p is "." or ".." || p.Contains(':'))) continue;
            var parent = tree;
            var folderPath = root;
            var ancestors = new List<DiskMapNode> { tree };
            for (var i = 0; i < parts.Length - 1; i++)
            {
                folderPath = Path.Combine(folderPath, parts[i]);
                if (!folders.TryGetValue(folderPath, out var child))
                {
                    child = new(parts[i], folderPath);
                    folders.Add(folderPath, child);
                    parent.Children.Add(child);
                }
                parent = child;
                ancestors.Add(parent);
            }
            var bytes = file.StorageInfo?.Identity is { } identity && !identities.Add(identity) ? 0 : file.SizeBytes;
            parent.Children.Add(new(parts[^1], path, file) { Bytes = bytes, FileCount = 1 });
            foreach (var ancestor in ancestors)
            {
                ancestor.Bytes = checked(ancestor.Bytes + bytes);
                ancestor.FileCount++;
            }
        }
        return tree;
    }

    /// <summary>Bound rendering cost without dropping any bytes or files. Groups can be opened.</summary>
    public static IReadOnlyList<DiskMapNode> GetPage(DiskMapNode folder, int limit = 60, DiskMapNode? include = null)
    {
        if (limit < 2) throw new ArgumentOutOfRangeException(nameof(limit));
        var sorted = folder.Children.OrderByDescending(n => n.Bytes).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (sorted.Count <= limit) return sorted;
        var visible = sorted.Take(limit - 1).ToList();
        if (include is not null && folder.Children.Contains(include) && !visible.Contains(include)) visible[^1] = include;
        var retained = visible.ToHashSet();
        var remainder = sorted.Where(n => !retained.Contains(n)).ToList();
        var group = new DiskMapNode($"Otros {remainder.Count} elementos", folder.FullPath)
        {
            IsGroup = true, Bytes = remainder.Sum(n => n.Bytes), FileCount = remainder.Sum(n => n.FileCount)
        };
        group.Children.AddRange(remainder);
        return visible.Append(group).ToList();
    }
}
