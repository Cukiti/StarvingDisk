using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public async Task FreshPairHashesDetectDifferentContentEvenWithOriginalSizeAndTimestamp()
    {
        var a = CreateFile("pair-a.txt", "AAAAAAAA"); var b = CreateFile("pair-b.txt", "AAAAAAAA");
        await new DuplicateDetectionService().DetectAsync([a, b]);
        var left = new FileItemViewModel(a); var right = new FileItemViewModel(b) { IsSelected = true };
        var decisions = (a.Hash, a.DuplicateGroupId, a.Category, a.SuggestedAction, a.Reason, b.Hash, b.DuplicateGroupId, b.Category, b.SuggestedAction, b.Reason);
        var service = new DuplicatePairVerifier();
        var first = await service.VerifyAsync(a, b);
        Assert.Equal(DuplicatePairOutcome.Equal, first.Outcome); Assert.NotNull(first.VerifiedUtc);
        File.WriteAllText(b.FullPath, "BBBBBBBB"); File.SetLastWriteTimeUtc(b.FullPath, b.ModifiedUtc);
        var second = await service.VerifyAsync(a, b);
        Assert.Equal(DuplicatePairOutcome.Different, second.Outcome);
        Assert.Equal(decisions, (a.Hash, a.DuplicateGroupId, a.Category, a.SuggestedAction, a.Reason, b.Hash, b.DuplicateGroupId, b.Category, b.SuggestedAction, b.Reason));
        Assert.False(left.IsSelected); Assert.True(right.IsSelected);
        Assert.Equal("AAAAAAAA", File.ReadAllText(a.FullPath)); Assert.Equal("BBBBBBBB", File.ReadAllText(b.FullPath));
    }

    [Fact]
    public async Task PairVerificationRejectsStaleMissingAndLockedFiles()
    {
        var a = CreateFile("available.txt", "original"); var b = CreateFile("stale.txt", "original");
        var service = new DuplicatePairVerifier();
        File.AppendAllText(b.FullPath, " changed");
        var changed = await service.VerifyAsync(a, b);
        Assert.Equal(DuplicatePairOutcome.Unavailable, changed.Outcome); Assert.Contains("cambió", changed.Message);
        File.Delete(b.FullPath);
        Assert.Equal(DuplicatePairOutcome.Unavailable, (await service.VerifyAsync(a, b)).Outcome);
        var c = CreateFile("locked.txt", "original");
        using (var writer = new FileStream(c.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(DuplicatePairOutcome.Unavailable, (await service.VerifyAsync(a, c)).Outcome);
        using var unlocked = new FileStream(a.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(unlocked.CanWrite);
    }

    [Fact]
    public async Task PairVerificationHasSizeCancellationDistinctPathAndProtectionGuards()
    {
        FileItem Fake(string name, long size) => new() { FullPath = Path.Combine(_root, name), Name = name, Extension = ".bin", SizeBytes = size };
        var service = new DuplicatePairVerifier();
        var large = Fake("never-opened.bin", DuplicatePairVerifier.MaximumPairBytes);
        Assert.Equal(DuplicatePairOutcome.Limited, (await service.VerifyAsync(large, Fake("also-not-opened.bin", 1))).Outcome);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.VerifyAsync(large, Fake("none.bin", 1), cancel.Token));
        var a = CreateFile("same-path.txt", "original");
        Assert.Equal(DuplicatePairOutcome.Unavailable, (await service.VerifyAsync(a, a)).Outcome);
        var protectedFile = CreateFile("desktop.ini", "original");
        Assert.Equal(DuplicatePairOutcome.Unavailable, (await service.VerifyAsync(a, protectedFile)).Outcome);
        var alias = AddHardLink(a, "shared-path.txt");
        Assert.Equal(DuplicatePairOutcome.Unavailable, (await service.VerifyAsync(a, VerifiedFileHasher.Capture(alias))).Outcome);
    }
}

public sealed partial class DuplicateComparisonTests
{
    private sealed class DelayedPairVerifier : IDuplicatePairVerifier
    {
        public List<TaskCompletionSource<DuplicatePairVerification>> Requests { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];
        public List<IProgress<DuplicatePairProgress>?> ProgressReports { get; } = [];
        public Task<DuplicatePairVerification> VerifyAsync(FileItem left, FileItem right, CancellationToken token = default,
            IProgress<DuplicatePairProgress>? progress = null)
        {
            var request = new TaskCompletionSource<DuplicatePairVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add(request); Tokens.Add(token); ProgressReports.Add(progress); return request.Task; // Deliberately ignores cancellation.
        }
        public void Complete() => Requests[^1].SetResult(new(DuplicatePairOutcome.Equal, "Coinciden durante esta prueba.", DateTime.UtcNow));
    }

    [Fact]
    public async Task ChangedPairDropsLateVerificationAndKeepsSingleActiveReader()
    {
        var a = Copy("a"); var b = Copy("b"); var c = Copy("c"); c.IsSelected = true;
        var verifier = new DelayedPairVerifier();
        using var model = new DuplicateComparisonViewModel([a, b, c], a, new Reader(), verifier);
        var pending = model.VerifyPairCommand.ExecuteAsync(null);
        Assert.True(model.IsVerifying); Assert.False(model.VerifyPairCommand.CanExecute(null));
        model.RightFile = c;
        Assert.True(verifier.Tokens[0].IsCancellationRequested);
        Assert.False(model.VerifyPairCommand.CanExecute(null)); Assert.Single(verifier.Requests);
        verifier.Complete(); await pending;
        Assert.Null(model.VerificationResult); Assert.False(model.IsVerifying);
        var next = model.VerifyPairCommand.ExecuteAsync(null); verifier.Complete(); await next;
        Assert.Equal(DuplicatePairOutcome.Equal, model.VerificationResult!.Outcome);
        model.LeftFile = b;
        Assert.Null(model.VerificationResult); Assert.True(c.IsSelected); Assert.False(a.IsSelected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrCloseCannotPublishAnIgnoredLateSuccess(bool close)
    {
        var a = Copy("a"); var b = Copy("b"); var verifier = new DelayedPairVerifier();
        using var model = new DuplicateComparisonViewModel([a, b], a, new Reader(), verifier);
        var pending = model.VerifyPairCommand.ExecuteAsync(null);
        if (close) model.Dispose(); else model.CancelPairVerificationCommand.Execute(null);
        Assert.True(verifier.Tokens[0].IsCancellationRequested);
        verifier.Complete(); await pending;
        Assert.Null(model.VerificationResult); Assert.False(model.IsVerifying);
        Assert.Equal(!close, model.VerifyPairCommand.CanExecute(null));
        Assert.False(model.CancelPairVerificationCommand.CanExecute(null));
        if (!close) Assert.Contains("cancelada", model.VerificationStatus);
    }
}
