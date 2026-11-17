namespace StarvingDisk.Models;

public enum RecoveryLocationState { Missing, Compatible, Changed, Unverifiable, Unavailable }
public sealed record RecoveryLocationObservation(string Path, RecoveryLocationState State, string Message);
public sealed record OperationRecoveryInspection(Guid Id, long Revision, OperationJournalState State,
    DateTime ObservedUtc, RecoveryLocationObservation Original, RecoveryLocationObservation? Destination, string Summary);
