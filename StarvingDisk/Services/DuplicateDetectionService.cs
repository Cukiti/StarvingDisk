using System.IO;
using System.Security;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class DuplicateDetectionService
{
    private readonly VerifiedFileHasher _hasher = new();

    public Task<DuplicateDetectionReport> DetectAsync(IList<FileItem> files,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var report = new DuplicateDetectionReport();
        var candidates = files.Where(f => f.SizeBytes > 0 && !f.IsProtected &&
            f.StorageInfo?.LinkCount is not > 1 && f.MatchedRuleName is null && f.UserDecision == FileDecision.None).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var file in candidates) VerifiedFileHasher.ClearPreviousResult(file);
        var hashed = new List<(FileItem File, VerifiedFileHash Result)>();
        foreach (var group in candidates.GroupBy(f => f.SizeBytes).Where(g => g.Count() > 1))
        {
            foreach (var file in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"Hash: {file.Name}");
                try
                {
                    var result = await _hasher.HashAsync(file, cancellationToken).ConfigureAwait(false);
                    hashed.Add((file, result));
                    report.Verified(file.FullPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                { VerifiedFileHasher.ReportFailure(report, file.FullPath, ex); }
            }
        }
        var valid = new List<(FileItem File, VerifiedFileHash Result)>();
        // Earlier files may have changed while later candidates were being read.
        foreach (var item in hashed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { _hasher.Validate(item.File, item.Result); valid.Add(item); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            { VerifiedFileHasher.ReportFailure(report, item.File.FullPath, ex); }
        }
        cancellationToken.ThrowIfCancellationRequested();
        // Publish after all cancellable work; no deletion is preselected.
        foreach (var item in valid) item.File.Hash = item.Result.Hash;
        foreach (var group in valid.GroupBy(x => x.Result.Hash).Where(g => g.Count() > 1))
        {
            var ordered = group.DistinctBy(x => x.Result.Identity)
                .OrderByDescending(x => x.File.ModifiedUtc).ThenBy(x => x.File.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.File.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
            if (ordered.Count < 2) continue;
            report.Confirmed(group.Key);
            var (keeper, keeperHash) = ordered[0];
            var retained = new RetainedDuplicate(keeper.FullPath, keeperHash.Identity, keeper.SizeBytes, keeper.CreatedUtc, keeper.ModifiedUtc);
            for (var i = 0; i < ordered.Count; i++)
            {
                var file = ordered[i].File;
                file.DuplicateGroupId = group.Key;
                file.Category = FileCategory.Duplicates;
                file.IsDuplicateKeeper = i == 0;
                file.DuplicateToRetain = i == 0 ? null : retained;
                file.SuggestedAction = i == 0 ? SuggestedAction.Review : SuggestedAction.KeepNewestDuplicate;
                file.Reason = i == 0 ? $"Contenido principal idéntico · conservar este ({ordered.Count} copias)"
                    : $"Contenido principal idéntico a «{keeper.Name}». Se volverá a comprobar la copia antes de retirarlo.";
                file.IsSafeSuggestion = false;
            }
        }
        return report;
    }, cancellationToken);
}
