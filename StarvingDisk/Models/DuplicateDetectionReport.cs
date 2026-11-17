namespace StarvingDisk.Models;

public enum DuplicateIssueKind { Unreadable, Changed, Protected, SharedIdentity, IdentityUnavailable, ResourceLimit }
public sealed record DuplicateIssue(string Path, DuplicateIssueKind Kind, string Reason);

/// <summary>Bounded diagnostics. Counts refer to distinct paths, never saved bytes.</summary>
public sealed class DuplicateDetectionReport
{
    private readonly List<DuplicateIssue> _issues = [];
    private readonly HashSet<string> _verified = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _groups = new(StringComparer.Ordinal);
    public IReadOnlyList<DuplicateIssue> Issues => _issues;
    public int TotalIssueCount { get; private set; }
    public bool IsPartial => TotalIssueCount > 0;
    public int VerifiedFileCount => _verified.Count;
    public int ConfirmedGroupCount => _groups.Count;
    public void AddIssue(string path, DuplicateIssueKind kind, string reason)
    {
        TotalIssueCount++;
        if (_issues.Count < 100) _issues.Add(new(path, kind, reason));
    }
    public void Verified(string path) => _verified.Add(path);
    public void Confirmed(string hash) => _groups.Add(hash);
    public void Merge(DuplicateDetectionReport other)
    {
        TotalIssueCount += other.TotalIssueCount;
        _issues.AddRange(other.Issues.Take(100 - _issues.Count));
        _verified.UnionWith(other._verified);
        _groups.UnionWith(other._groups);
    }
}
