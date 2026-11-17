using System.IO;

namespace StarvingDisk.Services;

internal static class PreviewCpuBudget
{
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    // Uses the child's retained native handle. Failure to observe CPU is a containment failure.
    internal static async Task WatchAsync(Func<bool> hasExited, Func<long> readUserTicks, Action terminate,
        CancellationToken token)
    {
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (hasExited()) return;
                if (readUserTicks() >= PreviewProcessJob.CpuTime.Ticks)
                    throw new IOException("La vista previa agotó su presupuesto de CPU.");
                await Task.Delay(PollInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch
        {
            terminate();
            throw;
        }
    }
}
