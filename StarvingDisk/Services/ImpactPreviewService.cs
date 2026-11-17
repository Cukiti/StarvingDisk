using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ImpactPreviewService
{
    public ImpactPreview Build(IEnumerable<FileItem> items, bool safeOnly, Func<FileItem, string>? destinationResolver = null,
        bool includeReviewedRecent = false)
    {
        var list = items.ToList();
        var actionable = list.Where(f =>
            (!f.IsProtected || (!safeOnly && includeReviewedRecent && f.CanReviewDespiteRecency)) &&
            !f.IsInventoryOnly && f.UserDecision != FileDecision.ReviewLater &&
            !(f.UserDecision == FileDecision.Keep && f.SuggestedAction is (SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)) &&
            f.SuggestedAction != SuggestedAction.Review &&
            (!safeOnly || f.IsSafeSuggestion)).ToList();

        var trashActions = new HashSet<SuggestedAction>
        {
            SuggestedAction.Trash,
            SuggestedAction.KeepNewestDuplicate
        };

        var toTrash = actionable.Where(f => trashActions.Contains(f.SuggestedAction)).ToList();
        var toMove = actionable.Where(f => !trashActions.Contains(f.SuggestedAction)).ToList();

        var groups = actionable
            .GroupBy(GroupKey)
            .OrderByDescending(g => g.Sum(x => x.SizeBytes))
            .Select(g =>
            {
                var first = g.First();
                var label = ClassificationService.ActionDisplayName(
                    first.SuggestedAction,
                    first.CustomDestination);
                // Organizar in-place: etiqueta más clara
                if (first.SuggestedAction is SuggestedAction.MoveToCustom or SuggestedAction.MoveToDocuments
                    && !string.IsNullOrWhiteSpace(first.CustomDestination))
                {
                    var leaf = Path.GetFileName(
                        first.CustomDestination.TrimEnd(
                            Path.DirectorySeparatorChar,
                            Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrEmpty(leaf))
                        label = $"Org · {ClassificationService.DisplayFolderLeaf(leaf)}";
                }
                else if (first.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)
                {
                    label = "Papelera de Windows";
                }

                return new ImpactGroup
                {
                    Title = ClassificationService.DisplayFolderLeaf(g.Key) is { Length: > 0 } pretty
                        ? pretty
                        : g.Key,
                    Count = g.Count(),
                    Bytes = g.Sum(x => x.SizeBytes),
                    ActionLabel = label
                };
            })
            .ToList();

        return new ImpactPreview
        {
            TotalFiles = list.Count,
            TrashCount = toTrash.Count,
            MoveCount = toMove.Count,
            ReviewCount = list.Count - actionable.Count,
            ProtectedCount = list.Count(f => f.IsProtected) - actionable.Count(f => f.IsProtected),
            ReviewedRecentCount = actionable.Count(f => f.IsProtectedByRecency),
            BytesToTrash = toTrash.Sum(f => f.SizeBytes),
            BytesToMove = toMove.Sum(f => f.SizeBytes),
            Groups = groups,
            SampleNames = actionable.Take(12).Select(f => f.Name).ToList(),
            Items = destinationResolver is null ? [] : actionable.Select(f => new ImpactItem(
                f.FullPath, f.Name, f.SizeBytes,
                trashActions.Contains(f.SuggestedAction) ? "A papelera" : "Mover",
                trashActions.Contains(f.SuggestedAction) ? "Papelera de Windows" : destinationResolver(f))
                { RetainedPath = trashActions.Contains(f.SuggestedAction) ? f.DuplicateToRetain?.Path : null }).ToList()
        };
    }

    private static string GroupKey(FileItem f)
    {
        // Organizar carpeta: agrupar por destino real (PDF, Word, Apps…)
        if (f.SuggestedAction is SuggestedAction.MoveToCustom or SuggestedAction.MoveToDocuments
            && !string.IsNullOrWhiteSpace(f.CustomDestination))
        {
            var leaf = Path.GetFileName(
                f.CustomDestination.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrEmpty(leaf))
                return leaf;
        }

        if (!string.IsNullOrEmpty(f.MatchedRuleName))
            return $"Regla · {f.MatchedRuleName}";

        return ClassificationService.CategoryDisplayName(f.Category);
    }
}
