namespace StarvingDisk.Models;

public enum ScanIssueKind { Protected, Unreadable, DepthLimit, ResourceLimit, VolumeBoundary }

public sealed record ScanIssue(string Path, ScanIssueKind Kind, string Reason);

public sealed record FolderUsage(string FullPath, string RelativePath, int FileCount, long Bytes);
