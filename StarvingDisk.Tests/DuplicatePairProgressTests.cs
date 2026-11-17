using System.IO;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public async Task PairProgressTracksBothRealReadsAndHoldsBothCopiesAgainstWriters()
    {
        var content = new string('A', VerifiedFileHasher.BlockSize * 3 + 17);
        var a = CreateFile("progress-a.bin", content); var b = CreateFile("progress-b.bin", content);
        var reports = new List<DuplicatePairProgress>(); var lockChecks = 0;
        var progress = new InlineProgress<DuplicatePairProgress>(p =>
        {
            reports.Add(p);
            if (p.Phase == DuplicatePairPhase.FirstCopy && p.BytesRead > 0)
            {
                Assert.Throws<IOException>(() => { using var write = File.Open(a.FullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); });
                Assert.Throws<IOException>(() => { using var write = File.Open(b.FullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); });
                lockChecks++;
            }
        });
        var result = await new DuplicatePairVerifier().VerifyAsync(a, b, progress: progress);
        Assert.Equal(DuplicatePairOutcome.Equal, result.Outcome); Assert.True(lockChecks > 0);
        Assert.Equal(0, reports[0].BytesRead);
        Assert.Equal(a.SizeBytes + b.SizeBytes, reports[^1].BytesRead);
        Assert.Equal(DuplicatePairPhase.Validating, reports[^1].Phase);
        Assert.Contains(reports, p => p.Phase == DuplicatePairPhase.SecondCopy);
        long previous = 0;
        foreach (var p in reports)
        {
            Assert.Equal(a.SizeBytes + b.SizeBytes, p.TotalBytes);
            Assert.InRange(p.BytesRead, previous, p.TotalBytes); previous = p.BytesRead;
        }
        using var firstWrite = File.Open(a.FullPath, FileMode.Open, FileAccess.Write, FileShare.None);
        using var secondWrite = File.Open(b.FullPath, FileMode.Open, FileAccess.Write, FileShare.None);
        Assert.True(firstWrite.CanWrite && secondWrite.CanWrite);
    }

    [Fact]
    public async Task CancellingFromPairProgressReleasesBothReadHandlesWithoutAResult()
    {
        var a = CreateFile("cancel-progress-a.txt", new string('A', VerifiedFileHasher.BlockSize * 2));
        var b = CreateFile("cancel-progress-b.txt", new string('A', VerifiedFileHasher.BlockSize * 2));
        using var cancel = new CancellationTokenSource();
        var reports = new List<DuplicatePairProgress>();
        var progress = new InlineProgress<DuplicatePairProgress>(p =>
        {
            reports.Add(p);
            if (p.BytesRead > 0) cancel.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DuplicatePairVerifier().VerifyAsync(a, b, cancel.Token, progress));
        Assert.DoesNotContain(reports, p => p.Phase == DuplicatePairPhase.Validating);
        using var firstWrite = File.Open(a.FullPath, FileMode.Open, FileAccess.Write, FileShare.None);
        using var secondWrite = File.Open(b.FullPath, FileMode.Open, FileAccess.Write, FileShare.None);
        Assert.True(firstWrite.CanWrite && secondWrite.CanWrite);
    }
}

public sealed partial class DuplicateComparisonTests
{
    private sealed class InlineProgressContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => callback(state);
    }

    [Fact]
    public async Task PairProgressRejectsRegressionsLateReportsAndNeverConfirmsEqualityBeforeValidation()
    {
        var a = Copy("a"); var b = Copy("b"); var c = Copy("c");
        var verifier = new DelayedPairVerifier();
        using var model = new DuplicateComparisonViewModel([a, b, c], a, new Reader(), verifier);
        Task pending;
        var priorContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new InlineProgressContext());
            pending = model.VerifyPairCommand.ExecuteAsync(null);
            verifier.ProgressReports[0]!.Report(new(123, 246, DuplicatePairPhase.FirstCopy));
            Assert.Equal(50d, model.VerificationProgressPercent);
            verifier.ProgressReports[0]!.Report(new(-1, 246, DuplicatePairPhase.FirstCopy));
            verifier.ProgressReports[0]!.Report(new(20, 246, DuplicatePairPhase.FirstCopy));
            verifier.ProgressReports[0]!.Report(new(200, 300, DuplicatePairPhase.SecondCopy));
            Assert.Equal(50d, model.VerificationProgressPercent);
            verifier.ProgressReports[0]!.Report(new(246, 246, DuplicatePairPhase.Validating));
            Assert.Equal(100d, model.VerificationProgressPercent);
            Assert.Contains("validando", model.VerificationProgressText);
            Assert.Null(model.VerificationResult); Assert.True(model.IsVerifying);
            model.CancelPairVerificationCommand.Execute(null);
            verifier.Complete();
        }
        finally { SynchronizationContext.SetSynchronizationContext(priorContext); }
        await pending;
        Assert.Null(model.VerificationResult); Assert.False(model.IsVerifying);
        verifier.ProgressReports[0]!.Report(new(0, 246, DuplicatePairPhase.FirstCopy));
        Assert.Equal(100d, model.VerificationProgressPercent);
        try
        {
            SynchronizationContext.SetSynchronizationContext(new InlineProgressContext());
            pending = model.VerifyPairCommand.ExecuteAsync(null);
            Assert.Null(model.VerificationProgress);
            verifier.ProgressReports[0]!.Report(new(246, 246, DuplicatePairPhase.Validating));
            Assert.Null(model.VerificationProgress);
            verifier.ProgressReports[1]!.Report(new(123, 246, DuplicatePairPhase.FirstCopy));
            Assert.Equal(50d, model.VerificationProgressPercent);
            model.RightFile = c;
            verifier.ProgressReports[1]!.Report(new(246, 246, DuplicatePairPhase.Validating));
            Assert.Null(model.VerificationProgress);
            verifier.Complete();
        }
        finally { SynchronizationContext.SetSynchronizationContext(priorContext); }
        await pending;
        Assert.Null(model.VerificationResult); Assert.False(model.IsVerifying);
    }
}
