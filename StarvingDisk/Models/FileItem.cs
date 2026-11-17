namespace StarvingDisk.Models;

public sealed class FileItem
{
    public required string FullPath { get; init; }
    public required string Name { get; init; }
    public required string Extension { get; init; }
    public string RelativePath { get; init; } = string.Empty;
    public bool IsInventoryOnly { get; init; }
    public FileDecision UserDecision { get; set; }
    public Guid? ProjectId { get; set; }
    public string? ProjectName { get; set; }
    public long SizeBytes { get; init; }
    public FileStorageInfo? StorageInfo { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime ModifiedUtc { get; init; }
    public DateTime? AccessedUtc { get; init; }
    public FileCategory Category { get; set; }
    public SuggestedAction SuggestedAction { get; set; } = SuggestedAction.Review;
    public string Reason { get; set; } = string.Empty;
    public string? Hash { get; set; }
    public string? DuplicateGroupId { get; set; }
    public bool IsDuplicateKeeper { get; set; }
    internal ExternalDuplicateReference? ExternalDuplicate { get; set; }
    internal RetainedDuplicate? DuplicateToRetain { get; set; }
    internal FileItem SnapshotForAction() => (FileItem)MemberwiseClone();
    internal bool IsExternalComparisonReference { get; init; }
    public bool IsSafeSuggestion { get; set; }

    /// <summary>Ruta destino cuando la acción es MoveToCustom (regla de usuario).</summary>
    public string? CustomDestination { get; set; }

    public string? MatchedRuleName { get; set; }

    /// <summary>Protegido por lista blanca o archivos recientes.</summary>
    public bool IsProtected { get; set; }
    public bool IsProtectedByRecency { get; set; }

    internal bool CanReviewDespiteRecency => IsProtected && IsProtectedByRecency &&
        UserDecision == FileDecision.None && !IsInventoryOnly && !IsExternalComparisonReference;

    public string? ProtectionReason { get; set; }

    // El nivel 100 queda reservado para una futura confirmación explícita del usuario.
    public ReviewPriority ReviewPriority => IsProtected || UserDecision == FileDecision.Keep
        ? ReviewPriority.Keep
        : UserDecision == FileDecision.ReviewLater ? ReviewPriority.Uncertain
        : ProjectId is not null ? ReviewPriority.ProbablyImportant : Category switch
        {
            FileCategory.Documents or FileCategory.Images or FileCategory.Media => ReviewPriority.ProbablyImportant,
            FileCategory.Duplicates when IsDuplicateKeeper => ReviewPriority.ProbablyImportant,
            FileCategory.Duplicates or FileCategory.Junk => ReviewPriority.ProbablyDisposable,
            FileCategory.Installers when SuggestedAction == SuggestedAction.Trash => ReviewPriority.ProbablyDisposable,
            _ => ReviewPriority.Uncertain
        };
}
