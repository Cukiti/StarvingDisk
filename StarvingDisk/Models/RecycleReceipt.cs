namespace StarvingDisk.Models;

public sealed record RecycleReceipt(string OriginalPath, string RecycledPath, long SizeBytes,
    DateTime ModifiedUtc, FileIdentity Identity)
{
    public string? VolumeRoot { get; init; }
}
public sealed record RecycleCapability(string RootPath, bool CanAttempt, string Reason);
