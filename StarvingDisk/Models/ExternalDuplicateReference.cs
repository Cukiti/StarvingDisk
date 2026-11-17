using System.IO;

namespace StarvingDisk.Models;

/// <summary>Session-only evidence, published only after both files pass full hashing and final validation.</summary>
internal sealed record ExternalDuplicateReference(string SourcePath, FileIdentity SourceIdentity, string CopyPath,
    FileIdentity CopyIdentity, long Bytes, DateTime CreatedUtc, DateTime ModifiedUtc, string Hash)
{
    internal FileItem CreateComparisonItem() => new()
    {
        FullPath = CopyPath, Name = Path.GetFileName(CopyPath), Extension = Path.GetExtension(CopyPath),
        SizeBytes = Bytes, CreatedUtc = CreatedUtc, ModifiedUtc = ModifiedUtc,
        StorageInfo = new(CopyIdentity, null, 1, null), Hash = Hash, DuplicateGroupId = Hash,
        IsInventoryOnly = true, IsExternalComparisonReference = true, IsProtected = true,
        ProtectionReason = "Referencia externa de solo lectura; no pertenece al inventario de limpieza.",
        SuggestedAction = SuggestedAction.Review, IsSafeSuggestion = false
    };
}
