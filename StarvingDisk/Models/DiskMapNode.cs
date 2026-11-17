namespace StarvingDisk.Models;

/// <summary>A node built exclusively from the captured inventory, without reading the disk again.</summary>
public sealed class DiskMapNode(string name, string fullPath, FileItem? file = null)
{
    public string Name { get; } = name;
    public string FullPath { get; } = fullPath;
    public FileItem? File { get; } = file;
    public bool IsFolder => File is null;
    public bool IsGroup { get; init; }
    public long Bytes { get; internal set; }
    public int FileCount { get; internal set; }
    public List<DiskMapNode> Children { get; } = [];
}
