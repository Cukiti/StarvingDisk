namespace StarvingDisk.Services;

/// <summary>Reject operations that the Shell does not mark for recycling; require a recycled item afterward.</summary>
public sealed class RecycleOperationGuard
{
    public const uint RecycleTransferFlag = 0x80;
    public const int Abort = unchecked((int)0x80004004);
    public bool RecyclingRequested { get; private set; }
    public bool RecyclingConfirmed { get; private set; }
    public int BeforeDelete(uint flags)
    {
        RecyclingRequested = (flags & RecycleTransferFlag) != 0;
        return RecyclingRequested ? 0 : Abort;
    }
    public int AfterDelete(int result, bool hasRecycledItem)
    {
        RecyclingConfirmed = RecyclingRequested && result >= 0 && hasRecycledItem;
        return RecyclingConfirmed ? 0 : Abort;
    }
}
