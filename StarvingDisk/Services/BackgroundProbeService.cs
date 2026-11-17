using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ProbeResult
{
    public int FileCount { get; init; }
    public long TotalBytes { get; init; }
    public int LikelyJunkCount { get; init; }
    public long LiberableBytesEstimate { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string FolderPath { get; init; } = string.Empty;
}

/// <summary>
/// Sondeo ligero (sin hash/OCR) de candidatos para revisión, sin prometer espacio recuperado.
/// </summary>
public sealed class BackgroundProbeService
{
    private readonly FilePreferenceStore _filePreferences;
    private readonly ProjectStore _projects;
    public BackgroundProbeService(FilePreferenceStore? filePreferences = null, ProjectStore? projects = null)
    {
        _filePreferences = filePreferences ?? new FilePreferenceStore();
        _projects = projects ?? new ProjectStore();
    }
    public async Task<ProbeResult?> ProbeAsync(
        string? folderPath,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        var protection = new ProtectionService();
        if (protection.GetPathProtectionReason(folderPath) is not null)
            return null;

        var result = await new FileScanService().ScanAsync(folderPath,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var files = result.Files.ToList();
        protection.Apply(files, settings);
        var decisions = _filePreferences.Load();
        FileDecisionService.Apply(files, decisions, cancellationToken);
        new ClassificationService().Classify(files, settings.Rules);
        FileDecisionService.Apply(files, decisions, cancellationToken);
        ProjectStore.Apply(files, _projects.Load(), cancellationToken);
        var candidates = files.Where(f => !f.IsProtected && f.SuggestedAction == SuggestedAction.Trash).ToList();
        return new ProbeResult
        {
            FolderPath = folderPath,
            FileCount = files.Count,
            TotalBytes = files.Sum(f => f.SizeBytes),
            LikelyJunkCount = candidates.Count,
            LiberableBytesEstimate = candidates.Sum(f => f.SizeBytes)
        };
    }
}
