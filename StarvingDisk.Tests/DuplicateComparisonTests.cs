using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class DuplicateComparisonTests
{
    private static FileItemViewModel Copy(string name, string? hash = null, string? group = null, uint links = 1, ulong id = 0) => new(new()
    {
        FullPath = "C:\\Comparison\\" + name, Name = name, Extension = ".txt", SizeBytes = 123,
        Hash = hash ?? new string('a', 64), DuplicateGroupId = group ?? hash ?? new string('a', 64),
        StorageInfo = new(new FileIdentity(1, id == 0 ? (ulong)name[0] : id, 0), 4096, links, null)
    });
    private sealed class Reader : IFilePreviewService
    {
        public List<string> Reads { get; } = [];
        public Task<FilePreviewResult> LoadAsync(FileItem file, CancellationToken token = default)
        { lock (Reads) Reads.Add(file.Name); return Task.FromResult(new FilePreviewResult(FilePreviewKind.Text, "Lectura de prueba", file.Name)); }
    }
    [Fact]
    public async Task ReadsOnlyTwoSelectedCopiesAfterStartWithoutChangingCleanupSelection()
    {
        var copies = new[] { Copy("uno"), Copy("dos"), Copy("tres") };
        copies[2].IsSelected = true;
        var reader = new Reader();
        using var model = new DuplicateComparisonViewModel(copies, copies[1], reader);
        Assert.Empty(reader.Reads);
        Assert.Same(copies[1], model.LeftFile);
        model.Start(); model.Start();
        await Task.WhenAll(model.LeftPreview.PendingLoad, model.RightPreview.PendingLoad);
        Assert.Equal(2, reader.Reads.Count);
        Assert.False(copies[0].IsSelected); Assert.False(copies[1].IsSelected); Assert.True(copies[2].IsSelected);
        model.RightFile = copies[2];
        await model.RightPreview.PendingLoad;
        Assert.Equal("tres", model.RightPreview.Result!.Text);
        Assert.Same(copies[1], model.LeftFile);
    }
    [Fact]
    public void ChangingReferenceKeepsDistinctMembersAndRejectsForeignSelection()
    {
        var a = Copy("a"); var b = Copy("b"); var c = Copy("c");
        using var model = new DuplicateComparisonViewModel([a, b, c], a, new Reader());
        model.LeftFile = b;
        Assert.NotSame(model.LeftFile, model.RightFile);
        Assert.DoesNotContain(b, model.RightChoices);
        model.RightFile = Copy("foreign");
        Assert.Null(model.RightFile);
    }
    [Fact]
    public void GroupRejectsUnverifiedForeignAndSharedStorageEntries()
    {
        var a = Copy("a"); var b = Copy("b");
        var sameIdentity = Copy("another-path", id: (ulong)'a');
        var repeatedPath = Copy("A");
        var otherHash = Copy("other", new string('b', 64));
        var malformed = Copy("malformed", "not-a-hash");
        var crossFolder = Copy("cross", group: "cross-" + new string('a', 64));
        var linked = Copy("linked", links: 2);
        var result = DuplicateComparisonViewModel.FindGroup([a, b, sameIdentity, repeatedPath, otherHash, malformed, crossFolder, linked], a);
        Assert.Equal(new[] { a, b }, result);
        Assert.Empty(DuplicateComparisonViewModel.FindGroup([b], a));
    }
    [Fact]
    public void SingleCopyCannotOpenComparison()
    {
        var a = Copy("a");
        Assert.Throws<ArgumentException>(() => new DuplicateComparisonViewModel([a], a));
    }
    [Fact]
    public async Task ClosingDuringDebounceCancelsBothPreviews()
    {
        var a = Copy("a"); var b = Copy("b"); var reader = new Reader();
        var model = new DuplicateComparisonViewModel([a, b], a, reader);
        model.Start();
        var pending = Task.WhenAll(model.LeftPreview.PendingLoad, model.RightPreview.PendingLoad);
        model.Dispose(); model.Dispose(); model.Start();
        await pending;
        Assert.Empty(reader.Reads);
        Assert.Null(model.LeftPreview.Result); Assert.Null(model.RightPreview.Result);
    }
    [Fact]
    public void LargeGroupKeepsAnchorAndReportsLimitedChoices()
    {
        var copies = Enumerable.Range(1, 205).Select(i => Copy("f" + i, id: (ulong)i)).ToArray();
        using var model = new DuplicateComparisonViewModel(copies, copies[^1], new Reader());
        Assert.Equal(200, model.Files.Count);
        Assert.Same(copies[^1], model.LeftFile);
        Assert.Contains("205", model.Summary);
    }
}
