using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public static class FileDecisionService
{
    public const string UserProtectionReason = "Protegido por decisión del usuario";
    public const string ReviewLaterReason = "Revisar después · excluido de cambios hasta restablecer la decisión";

    public static bool BlocksChanges(FileDecision decision) => decision is FileDecision.Protect or FileDecision.ReviewLater;

    public static void Apply(IEnumerable<FileItem> files, IReadOnlyDictionary<string, FileDecision> decisions,
        CancellationToken token = default)
    {
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            file.UserDecision = decisions.GetValueOrDefault(Path.GetFullPath(file.FullPath));
            if (file.UserDecision == FileDecision.Protect)
            {
                file.IsProtected = true;
                file.IsProtectedByRecency = false;
                file.ProtectionReason = UserProtectionReason;
                file.Reason = UserProtectionReason;
                file.SuggestedAction = SuggestedAction.Review;
                file.CustomDestination = null;
                file.IsSafeSuggestion = false;
            }
            else if (file.UserDecision == FileDecision.ReviewLater)
            {
                file.SuggestedAction = SuggestedAction.Review;
                file.CustomDestination = null;
                file.IsSafeSuggestion = false;
                if (!file.IsProtected) file.Reason = ReviewLaterReason;
            }
            else if (file.UserDecision == FileDecision.Keep && !file.IsProtected)
            {
                if (file.SuggestedAction is SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate)
                {
                    file.SuggestedAction = SuggestedAction.Review;
                    file.CustomDestination = null;
                }
                file.IsSafeSuggestion = false;
                file.Reason = "Conservar por decisión del usuario · se permite organizar con vista previa";
            }
        }
    }
}
