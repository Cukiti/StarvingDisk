namespace StarvingDisk.Models;

public enum FailureOrigin { Startup, Dispatcher, Background, WindowsForms }
public enum FailureKind { Unexpected, Cancelled, InputOutput, AccessDenied, InvalidState }
public sealed record LocalFailureReport(int SchemaVersion, Guid Id, DateTime OccurredUtc,
    FailureOrigin Origin, FailureKind Kind, int ErrorCode, string ApplicationVersion, string RuntimeVersion);
