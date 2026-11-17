using System.ComponentModel;
using System.IO;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class PreviewCpuBudgetTests
{
    [Fact]
    public async Task ExhaustedBudgetTerminatesWithoutWaitingForNativeQuota()
    {
        var stopped = 0;
        await Assert.ThrowsAsync<IOException>(() => PreviewCpuBudget.WatchAsync(() => false,
            () => PreviewProcessJob.CpuTime.Ticks, () => stopped++, default));
        Assert.Equal(1, stopped);
    }
    [Fact]
    public async Task AccumulatedCpuIsCheckedAgainAfterTheFirstSample()
    {
        var reads = 0;
        var stopped = false;
        await Assert.ThrowsAsync<IOException>(() => PreviewCpuBudget.WatchAsync(() => false,
            () => ++reads == 1 ? 0 : PreviewProcessJob.CpuTime.Ticks + 1, () => stopped = true, default));
        Assert.Equal(2, reads);
        Assert.True(stopped);
    }
    [Fact]
    public async Task ExitedProcessDoesNotReadAnUnusedCounterOrTerminate()
    {
        await PreviewCpuBudget.WatchAsync(() => true, () => throw new InvalidOperationException(),
            () => throw new InvalidOperationException(), default);
    }
    [Fact]
    public async Task FailedCounterReadFailsClosed()
    {
        var stopped = false;
        await Assert.ThrowsAsync<Win32Exception>(() => PreviewCpuBudget.WatchAsync(() => false,
            () => throw new Win32Exception(5), () => stopped = true, default));
        Assert.True(stopped);
    }
    [Fact]
    public async Task CancellationBeforeStartingDoesNotTouchTheProcess()
    {
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PreviewCpuBudget.WatchAsync(
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            () => throw new InvalidOperationException(), canceled.Token));
    }
    [Fact]
    public async Task CancellationStopsAnIdleWatcherWithoutReportingCpuExhaustion()
    {
        using var cancel = new CancellationTokenSource();
        var stopped = false;
        var watch = PreviewCpuBudget.WatchAsync(() => false, () => { cancel.Cancel(); return 0; }, () => stopped = true, cancel.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch);
        Assert.False(stopped); // The owner performs normal cancellation cleanup of the Job.
    }
}
