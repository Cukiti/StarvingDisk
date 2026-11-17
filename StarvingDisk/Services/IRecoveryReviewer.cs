using StarvingDisk.Models;

namespace StarvingDisk.Services;

public interface IRecoveryReviewer
{
    OperationRecoveryPlan ReviewRecovery(Guid id);
    OperationRecoveryInspection InspectRecovery(Guid id);
}
