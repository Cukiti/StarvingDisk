namespace StarvingDisk.Models;

/// <summary>Volume and 128-bit file ID observed during this scan, not a permanent identity.</summary>
public readonly record struct FileIdentity(ulong Volume, ulong Low, ulong High);

public sealed record FileStorageInfo(FileIdentity? Identity, long? AllocatedBytes, uint? LinkCount, string? Issue)
{
    // Fallback for checking this open file at this path. It can change after a rename on FAT.
    public FileIdentity? PathIdentity { get; init; }
}

/// <summary>Only complete measurements are presented as totals; unknown identity never means unique.</summary>
public sealed record StorageSummary(long? DistinctLogicalBytes, long? AllocatedBytes,
    int SharedPathCount, int IdentityUnavailableCount, int AllocationUnavailableCount)
{
    public static StorageSummary FromFiles(IEnumerable<FileItem> files)
    {
        var seen = new HashSet<FileIdentity>();
        long logical = 0, allocated = 0;
        int shared = 0, unknownIdentity = 0, unknownAllocation = 0;
        foreach (var file in files)
        {
            if (file.StorageInfo?.Identity is not { } identity)
            {
                unknownIdentity++;
                if (file.StorageInfo?.AllocatedBytes is null) unknownAllocation++;
                continue;
            }
            if (!seen.Add(identity)) { shared++; continue; }
            logical = checked(logical + file.SizeBytes);
            if (file.StorageInfo?.AllocatedBytes is { } size) allocated = checked(allocated + size);
            else unknownAllocation++;
        }
        return new(unknownIdentity == 0 ? logical : null,
            unknownIdentity == 0 && unknownAllocation == 0 ? allocated : null,
            shared, unknownIdentity, unknownAllocation);
    }
}
