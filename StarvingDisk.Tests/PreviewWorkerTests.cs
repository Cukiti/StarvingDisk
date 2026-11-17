using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class PreviewWorkerTests
{
    private static bool IsAlive(int id)
    {
        try { using var process = Process.GetProcessById(id); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }

    [Fact]
    public async Task WorkerHardeningDoesNotLowerTheParentToken()
    {
        using var parent = Process.GetCurrentProcess();
        var before = PreviewWorkerSecurity.Read(parent.Handle);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<IOException>(() => PreviewWorkerProcess.RunAsync(async (process, _, ct) =>
        {
            Assert.True(PreviewWorkerSecurity.Read(process.Handle).IsHardened);
            Assert.Equal(before, PreviewWorkerSecurity.Read(parent.Handle));
            process.StandardInput.Close();
            return await PreviewWorkerProcess.ReadPixelsAsync(process.StandardOutput.BaseStream, 512, ct);
        }, timeout.Token));
        Assert.Equal(before, PreviewWorkerSecurity.Read(parent.Handle));
    }

    [Fact]
    public async Task WorkerStartsWithMinimalEnvironmentAndDiagnosticsDisabled()
    {
        var name = "STARVINGDISK_TEST_SECRET_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, "disposable-test-value");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAnyAsync<IOException>(() => PreviewWorkerProcess.RunAsync(async (process, _, ct) =>
            {
                Assert.False(process.StartInfo.Environment.ContainsKey(name));
                Assert.False(process.StartInfo.Environment.ContainsKey("DOTNET_STARTUP_HOOKS"));
                Assert.Equal("0", process.StartInfo.Environment["DOTNET_EnableDiagnostics"]);
                process.StandardInput.Close();
                return await PreviewWorkerProcess.ReadPixelsAsync(process.StandardOutput.BaseStream, 512, ct);
            }, timeout.Token));
        }
        finally { Environment.SetEnvironmentVariable(name, null); }
    }

    [Fact]
    public async Task WorkerHasNativeResourceLimitsBeforeReceivingAnyImageAndIsKilledOnCancellation()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var id = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PreviewWorkerProcess.RunAsync<int>(async (process, job, ct) =>
        {
            id = process.Id;
            Assert.NotEqual(Environment.ProcessId, id);
            Assert.True(job.Contains(process.Handle));
            var security = PreviewWorkerSecurity.Read(process.Handle);
            Assert.True(security.IsHardened);
            Assert.InRange(security.Integrity, 0u, PreviewWorkerSecurity.LowIntegrity);
            Assert.InRange(security.PrivilegeCount, 0, 1);
            Assert.True(security.OnlyTraversePrivileges);
            var container = PreviewWorkerSecurity.ReadContainer(process.Handle);
            Assert.True(container.IsAppContainer);
            Assert.Equal(0, container.CapabilityCount);
            var limits = job.ReadLimits();
            Assert.Equal(PreviewProcessJob.LimitFlags, limits.Flags);
            Assert.Equal((ulong)PreviewProcessJob.MemoryBytes, limits.Memory);
            Assert.Equal(PreviewProcessJob.CpuTime.Ticks, limits.CpuTicks);
            Assert.Equal(1u, limits.ActiveProcesses);
            Assert.Equal(IntPtr.Zero, process.MainWindowHandle);
            cancellation.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }, cancellation.Token));
        Assert.NotEqual(0, id);
        Assert.False(IsAlive(id));
    }

    [Fact]
    public async Task JobClosureKillsTheBlockedWorkerWithoutDependingOnItsCooperation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var id = 0;
        await PreviewWorkerProcess.RunAsync(async (process, job, ct) =>
        {
            id = process.Id;
            Assert.False(process.HasExited);
            job.Dispose();
            await process.WaitForExitAsync(ct);
            return 0;
        }, timeout.Token);
        Assert.False(IsAlive(id));
    }

    [Fact]
    public async Task WallTimeDeadlineTerminatesAWorkerBlockedWaitingForInput()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var id = 0;
        var stopwatch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PreviewWorkerProcess.RunAsync<int>(async (process, _, ct) =>
        {
            id = process.Id;
            timeout.CancelAfter(TimeSpan.FromMilliseconds(120));
            await process.StandardOutput.BaseStream.ReadExactlyAsync(new byte[20], ct);
            return 0;
        }, timeout.Token));
        Assert.False(IsAlive(id));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task CancellationBeforeStartingNeverLaunchesTheWorker()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var called = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PreviewWorkerProcess.RunAsync((_, _, _) =>
        { called = true; return Task.FromResult(1); }, cancellation.Token));
        Assert.False(called);
    }

    [Fact]
    public async Task InvalidRequestExitsWithoutProducingAFrameOrShowingAWindow()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var id = 0;
        await Assert.ThrowsAnyAsync<IOException>(() => PreviewWorkerProcess.RunAsync(async (process, _, ct) =>
        {
            id = process.Id;
            await process.StandardInput.BaseStream.WriteAsync(new byte[28], ct);
            process.StandardInput.Close();
            return await PreviewWorkerProcess.ReadPixelsAsync(process.StandardOutput.BaseStream, 512, ct);
        }, timeout.Token));
        Assert.False(IsAlive(id));
    }

    [Theory]
    [InlineData(0, 1, 0, 1, 1)]
    [InlineData(1, 0, 0, 1, 1)]
    [InlineData(-1, 1, -4, 1, 1)]
    [InlineData(513, 1, 2052, 1, 1)]
    [InlineData(1, 513, 2052, 1, 1)]
    [InlineData(1, 1, int.MaxValue, 1, 1)]
    [InlineData(1, 1, 4, 0, 1)]
    [InlineData(1, 1, 4, 1, 2)]
    public async Task InvalidFrameHeaderIsRejectedBeforeAllocatingItsClaimedPayload(int width, int height, int length, int validMagic, int version)
    {
        using var stream = Frame(width, height, length, validMagic != 0, version);
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewWorkerProcess.ReadPixelsAsync(stream, 512, CancellationToken.None));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task TruncatedOrTrailingPixelsAreRejected(int length)
    {
        using var header = Frame(1, 1, 4, true, 1);
        using var stream = new MemoryStream(header.ToArray().Concat(new byte[length]).ToArray());
        if (length == 3)
            await Assert.ThrowsAsync<EndOfStreamException>(() => PreviewWorkerProcess.ReadPixelsAsync(stream, 512, CancellationToken.None));
        else
            await Assert.ThrowsAsync<InvalidDataException>(() => PreviewWorkerProcess.ReadPixelsAsync(stream, 512, CancellationToken.None));
    }

    private static MemoryStream Frame(int width, int height, int length, bool validMagic, int version)
    {
        var bytes = new byte[20];
        var fields = new[] { validMagic ? PreviewWorkerHost.ResponseMagic : 0, version == 1 ? PreviewWorkerHost.Version : -1, width, height, length };
        for (var i = 0; i < fields.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), fields[i]);
        return new(bytes);
    }
}
