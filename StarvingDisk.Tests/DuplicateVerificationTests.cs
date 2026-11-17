using System.IO;
using System.Security.Cryptography;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private sealed class InlineProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    [Fact]
    public async Task BlockHashMatchesFullSha256AndReportsBoundedReads()
    {
        var data = new byte[VerifiedFileHasher.BlockSize * 3 + 17];
        Random.Shared.NextBytes(data);
        var file = CreateFile("hash.bin");
        File.WriteAllBytes(file.FullPath, data);
        var snapshot = VerifiedFileHasher.Capture(file.FullPath);
        var observations = new List<long>();
        var result = await new VerifiedFileHasher().HashAsync(snapshot, bytesRead: new InlineProgress<long>(observations.Add));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), result.Hash);
        Assert.Equal(data.Length, observations[^1]);
        long previous = 0;
        foreach (var count in observations) { Assert.InRange(count - previous, 1, VerifiedFileHasher.BlockSize); previous = count; }
    }

    [Fact]
    public async Task CancellationAfterFirstBlockInterruptsOneLargeFileAndReleasesHandle()
    {
        var file = CreateFile("grande.bin");
        using (var stream = File.OpenWrite(file.FullPath)) stream.SetLength(VerifiedFileHasher.BlockSize * 16);
        var snapshot = VerifiedFileHasher.Capture(file.FullPath);
        using var cancellation = new CancellationTokenSource();
        long bytes = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new VerifiedFileHasher().HashAsync(snapshot,
            cancellation.Token, new InlineProgress<long>(count => { bytes = count; cancellation.Cancel(); })));
        Assert.InRange(bytes, 1, VerifiedFileHasher.BlockSize);
        using var writer = new FileStream(file.FullPath, FileMode.Open, FileAccess.Write, FileShare.None);
        Assert.True(writer.CanWrite);
    }

    [Fact]
    public async Task WriterCannotModifyContentWhileHashIsBeingRead()
    {
        var file = CreateFile("lectura.bin", new string('X', VerifiedFileHasher.BlockSize * 2));
        var attempted = false;
        await new VerifiedFileHasher().HashAsync(file, bytesRead: new InlineProgress<long>(_ =>
        {
            attempted = true;
            Assert.Throws<IOException>(() =>
            {
                using var writer = new FileStream(file.FullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            });
        }));
        Assert.True(attempted);
    }

    [Fact]
    public async Task SameNameAndSizeWithDifferentContentsAreNotDuplicates()
    {
        var files = new[] { CreateFile("A/informe.txt", "AAAA"), CreateFile("B/informe.txt", "BBBB") };
        var report = await new DuplicateDetectionService().DetectAsync(files);
        Assert.Equal(0, report.ConfirmedGroupCount);
        Assert.Equal(2, report.VerifiedFileCount);
        Assert.False(report.IsPartial);
        Assert.All(files, f => Assert.Null(f.DuplicateGroupId));
    }

    [Fact]
    public async Task DifferentNamesWithSameContentsFormOneUnselectedGroup()
    {
        var files = new[] { CreateFile("vacaciones.bin", "contenido idéntico"), CreateFile("copia diferente.bin", "contenido idéntico") };
        var report = await new DuplicateDetectionService().DetectAsync(files);
        Assert.Equal(1, report.ConfirmedGroupCount);
        Assert.False(report.IsPartial);
        Assert.All(files, f => Assert.Equal(64, f.DuplicateGroupId!.Length));
        Assert.All(files, f => Assert.False(new FileItemViewModel(f).IsSelected));
    }

    [Fact]
    public async Task LockedFileIsReportedWhileOtherCopiesAreVerified()
    {
        var files = new[] { CreateFile("bloqueado.txt", "AAAA"), CreateFile("a.txt", "AAAA"), CreateFile("b.txt", "AAAA") };
        using var locked = new FileStream(files[0].FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var report = await new DuplicateDetectionService().DetectAsync(files);
        Assert.Equal(1, report.ConfirmedGroupCount);
        Assert.True(report.IsPartial);
        Assert.Contains(report.Issues, i => i.Path == files[0].FullPath && i.Kind == DuplicateIssueKind.Unreadable);
        Assert.Null(files[0].Hash);
        Assert.Null(files[0].DuplicateGroupId);
    }

    [Fact]
    public async Task StaleSnapshotIsRejectedWithoutReusingPreviousHash()
    {
        var files = new[] { CreateFile("a.txt", "AAAA"), CreateFile("b.txt", "AAAA") };
        files[0].Hash = files[1].Hash = new string('a', 64);
        File.WriteAllText(files[0].FullPath, "BBBBB");
        var report = await new DuplicateDetectionService().DetectAsync(files);
        Assert.Contains(report.Issues, i => i.Kind == DuplicateIssueKind.Changed);
        Assert.Equal(0, report.ConfirmedGroupCount);
        Assert.Null(files[0].Hash);
        Assert.All(files, f => Assert.Null(f.DuplicateGroupId));
    }

    [Fact]
    public async Task FileChangedAfterItsHashIsDiscardedBeforePublishingGroup()
    {
        var files = new[] { CreateFile("primero.txt", "AAAA"), CreateFile("segundo.txt", "AAAA") };
        var report = await new DuplicateDetectionService().DetectAsync(files, new InlineProgress<string>(name =>
        {
            if (name == "Hash: segundo.txt") File.SetLastWriteTimeUtc(files[0].FullPath, DateTime.UtcNow);
        }));
        Assert.Contains(report.Issues, i => i.Path == files[0].FullPath && i.Kind == DuplicateIssueKind.Changed);
        Assert.Equal(0, report.ConfirmedGroupCount);
        Assert.Null(files[0].Hash);
        Assert.All(files, f => Assert.Null(f.DuplicateGroupId));
    }

    [Fact]
    public async Task CancellationDoesNotPublishPartiallyVerifiedLocalGroups()
    {
        var files = new[] { CreateFile("a.txt", "AAAA"), CreateFile("b.txt", "AAAA") };
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DuplicateDetectionService().DetectAsync(files,
            new InlineProgress<string>(name => { if (name == "Hash: b.txt") cancellation.Cancel(); }), cancellation.Token));
        Assert.All(files, f => { Assert.Null(f.Hash); Assert.Null(f.DuplicateGroupId); });
    }

    [Fact]
    public async Task RerunningDetectionRemovesAnOutdatedDuplicateClassification()
    {
        var files = new[] { CreateFile("a.txt", "AAAA"), CreateFile("b.txt", "AAAA") };
        var detector = new DuplicateDetectionService();
        await detector.DetectAsync(files);
        File.WriteAllText(files[1].FullPath, "BBBBB");
        var report = await detector.DetectAsync(files);
        Assert.True(report.IsPartial);
        Assert.All(files, f => Assert.Null(f.DuplicateGroupId));
        Assert.All(files, f => Assert.NotEqual(SuggestedAction.KeepNewestDuplicate, f.SuggestedAction));
    }

    [Fact]
    public async Task CrossFolderRecomputesSourceHashRatherThanTrustingCachedValue()
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        var copy = CreateFile("fuera/b.txt", "BBBB");
        file.Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(copy.FullPath))).ToLowerInvariant();
        var report = await new CrossFolderDuplicateService().DetectAsync([file], [Path.GetDirectoryName(copy.FullPath)!]);
        Assert.Equal(0, report.ConfirmedGroupCount);
        Assert.Null(file.DuplicateGroupId);
        Assert.Null(file.Hash);
    }

    [Fact]
    public async Task CrossFolderCancellationIsNeverSwallowed()
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        var copy = CreateFile("fuera/b.txt", "AAAA");
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new CrossFolderDuplicateService().DetectAsync([file],
            [Path.GetDirectoryName(copy.FullPath)!], new InlineProgress<string>(name =>
            { if (name.StartsWith("Cross-dup:")) cancellation.Cancel(); }), cancellation.Token));
        Assert.Null(file.DuplicateGroupId);
    }

    [Fact]
    public async Task CrossFolderFileDisappearingDuringSearchIsReported()
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        var copy = CreateFile("fuera/b.txt", "AAAA");
        var report = await new CrossFolderDuplicateService().DetectAsync([file], [Path.GetDirectoryName(copy.FullPath)!],
            new InlineProgress<string>(name => { if (name.StartsWith("Cross-dup:")) File.Delete(copy.FullPath); }));
        Assert.True(report.IsPartial);
        Assert.Contains(report.Issues, i => i.Path == copy.FullPath);
        Assert.Null(file.DuplicateGroupId);
    }

    [Fact]
    public async Task CrossFolderHardLinkIsNotAnIndependentCopyEvenWithoutCapturedMetadata()
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        var alias = AddHardLink(file, "fuera/b.txt");
        var report = await new CrossFolderDuplicateService().DetectAsync([file], [Path.GetDirectoryName(alias)!]);
        Assert.Equal(0, report.ConfirmedGroupCount);
        Assert.Contains(report.Issues, i => i.Kind == DuplicateIssueKind.SharedIdentity);
        Assert.Null(file.DuplicateGroupId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task CrossFolderLimitsProduceExplicitPartialResults(int limit)
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        CreateFile("fuera/primero.txt", "BBBB");
        CreateFile("fuera/segundo.txt", "CCCC");
        CreateFile("fuera/mas/tercero.txt", "DDDD");
        var options = limit switch
        {
            0 => new DuplicateSearchOptions { MaxFiles = 1 },
            1 => new DuplicateSearchOptions { MaxCandidatesPerSize = 1 },
            2 => new DuplicateSearchOptions { MaxIndexedFiles = 1 },
            3 => new DuplicateSearchOptions { MaxDepth = 0 },
            _ => new DuplicateSearchOptions { MaxDirectories = 1 }
        };
        var report = await new CrossFolderDuplicateService(options).DetectAsync([file], [Path.Combine(_root, "fuera")]);
        Assert.True(report.IsPartial);
        Assert.Contains(report.Issues, i => i.Kind == DuplicateIssueKind.ResourceLimit);
        Assert.Null(file.DuplicateGroupId);
    }

    [Fact]
    public void InvalidSearchLimitsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CrossFolderDuplicateService(new DuplicateSearchOptions { MaxFiles = 0 }));
    }

    [Fact]
    public async Task CrossFolderSkipsProtectedSubtreesAndReportsThem()
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        CreateFile("fuera/AppData/no-leer.txt", "AAAA");
        var report = await new CrossFolderDuplicateService().DetectAsync([file], [Path.Combine(_root, "fuera")]);
        Assert.Contains(report.Issues, i => i.Kind == DuplicateIssueKind.Protected);
        Assert.Equal(0, report.VerifiedFileCount);
        Assert.Null(file.DuplicateGroupId);
    }

    [Fact]
    public void DuplicateDiagnosticsAreBoundedButKeepTrueIssueCount()
    {
        var first = new DuplicateDetectionReport();
        var second = new DuplicateDetectionReport();
        for (var i = 0; i < 150; i++) first.AddIssue($"a{i}", DuplicateIssueKind.Unreadable, "test");
        for (var i = 0; i < 70; i++) second.AddIssue($"b{i}", DuplicateIssueKind.Changed, "test");
        first.Verified("C:\\a"); second.Verified("c:\\A");
        first.Confirmed("hash"); second.Confirmed("hash");
        first.Merge(second);
        Assert.Equal(220, first.TotalIssueCount);
        Assert.Equal(100, first.Issues.Count);
        Assert.Equal(1, first.VerifiedFileCount);
        Assert.Equal(1, first.ConfirmedGroupCount);
    }

    [Fact]
    public async Task ScanViewModelExposesReportAndClearsItForRecursiveInventory()
    {
        CreateFile("entrada/a.txt", "AAAA");
        CreateFile("entrada/b.txt", "AAAA");
        _store.Save(new AppSettings { ProtectRecentDays = 0, DetectCrossFolderDuplicates = false,
            DetectInstalledSoftware = false, EnableOcrHints = false, Rules = [] });
        var scan = CreateDriveScan(new DriveDiscoveryService(() => []));
        scan.SelectFolder(Path.Combine(_root, "entrada"));
        await scan.ScanAsync();
        Assert.NotNull(scan.DuplicateReport);
        Assert.Equal(1, scan.DuplicateReport.ConfirmedGroupCount);
        Assert.Contains("1 grupos", scan.DuplicateStatusText);
        scan.IncludeSubfolders = true;
        await scan.ScanAsync();
        Assert.Null(scan.DuplicateReport);
        Assert.Empty(scan.DuplicateIssues);
        Assert.Contains("no ejecutada", scan.DuplicateStatusText);
    }

    [Fact]
    public async Task RepeatedExternalRootDoesNotInventTruncationAtDirectoryLimit()
    {
        var file = CreateFile("entrada/a.txt", "AAAA");
        var copy = CreateFile("fuera/b.txt", "AAAA");
        var root = Path.GetDirectoryName(copy.FullPath)!;
        var report = await new CrossFolderDuplicateService(new DuplicateSearchOptions { MaxDirectories = 1 })
            .DetectAsync([file], [root, root + Path.DirectorySeparatorChar]);
        Assert.False(report.IsPartial);
        Assert.Equal(1, report.ConfirmedGroupCount);
    }

    [Fact]
    public async Task LongUnicodePathCanBeHashedAndVerified()
    {
        var relative = string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("carpeta ñ con espacio", 12)) + "\\sin extensión";
        var file = CreateFile(relative, "contenido Unicode áéíóú");
        var result = await new VerifiedFileHasher().HashAsync(file);
        Assert.Equal(64, result.Hash.Length);
        new VerifiedFileHasher().Validate(file, result);
    }
}
