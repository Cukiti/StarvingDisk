namespace StarvingDisk.Models;

internal sealed record RetainedDuplicate(string Path, FileIdentity Identity, long SizeBytes, DateTime CreatedUtc, DateTime ModifiedUtc);
