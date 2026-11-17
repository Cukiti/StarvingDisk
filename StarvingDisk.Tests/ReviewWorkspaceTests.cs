using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class ReviewWorkspaceTests
{
    private static FileItem Sample(string name, long bytes = 1, DateTime? modified = null, DateTime? accessed = null) => new()
    {
        FullPath = @"C:\Universidad\" + name, Name = name, Extension = ".pdf", SizeBytes = bytes,
        ModifiedUtc = modified ?? DateTime.UnixEpoch, AccessedUtc = accessed, ProjectName = "Universidad · Cálculo"
    };

    [Theory]
    [InlineData("calculo pdf", true)]
    [InlineData("universidad tesis", true)]
    [InlineData("\"tesis final\"", true)]
    [InlineData("tesis -copia", true)]
    [InlineData("tesis -pdf", false)]
    [InlineData("tesis excel", false)]
    [InlineData("\"final tesis\"", false)]
    [InlineData("\"tesis final", true)]
    [InlineData("   ", true)]
    public void SearchCombinesFieldsPhrasesExclusionsAndAccents(string query, bool expected)
        => Assert.Equal(expected, FileSearchQuery.Parse(query).Matches(Sample("Tésis final.pdf")));

    [Fact]
    public void LargeAndPendingViewsDoNotConfuseSizeWithPermissionToDelete()
    {
        var file = Sample("Tesis.pdf", FileListOrdering.LargeFileBytes);
        Assert.True(FileListOrdering.MatchesView(file, ReviewView.Large));
        Assert.False(FileListOrdering.MatchesView(Sample("small.pdf", FileListOrdering.LargeFileBytes - 1), ReviewView.Large));
        Assert.False(FileListOrdering.MatchesView(file, ReviewView.Pending));
        file.UserDecision = FileDecision.ReviewLater;
        Assert.True(FileListOrdering.MatchesView(file, ReviewView.Pending));
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.False(new FileItemViewModel(file).CanSelect);
    }

    [Fact]
    public void SortingIsAppliedToAllMatchesBeforeTheDisplayLimit()
    {
        var files = Enumerable.Range(0, 2100).Select(i => Sample($"{i}.pdf", i)).ToList();
        var page = FileListOrdering.Sort(files, f => f, FileSort.Largest).Take(2000).ToList();
        Assert.Equal(2099, page[0].SizeBytes);
        Assert.DoesNotContain(page, f => f.SizeBytes < 100);
        var old = Sample("z.pdf", 1, DateTime.UnixEpoch);
        var recent = Sample("a.pdf", 20, DateTime.UtcNow);
        Assert.Same(old, FileListOrdering.Sort([recent, old], f => f, FileSort.Oldest).First());
        Assert.Same(recent, FileListOrdering.Sort([old, recent], f => f, FileSort.Name).First());
    }

    [Fact]
    public void DateFiltersDistinguishModifiedAccessedAndUnavailableAndKeepExistingDecisions()
    {
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var large = Sample("reciente.pdf", FileListOrdering.LargeFileBytes, now.AddDays(-2), now.AddDays(-90));
        var newerAccess = Sample("anterior.pdf", modified: now.AddDays(-366), accessed: now.AddDays(-3));
        var unknown = Sample("sin-dato.pdf", modified: now.AddDays(-367));
        large.UserDecision = FileDecision.Keep;
        Assert.True(FileListOrdering.MatchesView(large, ReviewView.Large));
        Assert.True(FileListOrdering.MatchesDate(large, FileDateFilter.Accessed90, now));
        Assert.False(FileListOrdering.MatchesDate(large, FileDateFilter.Modified90, now));
        Assert.True(FileListOrdering.MatchesDate(newerAccess, FileDateFilter.Modified365, now));
        Assert.False(FileListOrdering.MatchesDate(newerAccess, FileDateFilter.Accessed90, now));
        Assert.False(FileListOrdering.MatchesDate(unknown, FileDateFilter.Accessed365, now));
        Assert.True(FileListOrdering.MatchesDate(unknown, FileDateFilter.AccessUnknown, now));
        Assert.Equal([large, newerAccess, unknown], FileListOrdering.Sort([unknown, newerAccess, large], file => file, FileSort.OldestAccess));
        Assert.Equal(FileDecision.Keep, large.UserDecision);
        Assert.False(new FileItemViewModel(large).CanSendToRecycleBin);
    }

    [Fact]
    public void PreviewListsEveryActionAndExcludesDeferredAndKeptTrash()
    {
        var move = Sample("move.pdf", 100); move.SuggestedAction = SuggestedAction.MoveToDocuments;
        var trash = Sample("trash.pdf", 20); trash.SuggestedAction = SuggestedAction.Trash;
        var later = Sample("later.pdf", 500); later.SuggestedAction = SuggestedAction.MoveToDocuments; later.UserDecision = FileDecision.ReviewLater;
        var keep = Sample("keep.pdf", 900); keep.SuggestedAction = SuggestedAction.Trash; keep.UserDecision = FileDecision.Keep;
        var preview = new ImpactPreviewService().Build([move, trash, later, keep], false, _ => @"C:\Universidad\PDF");
        Assert.Equal(2, preview.Items.Count);
        Assert.Equal(2, preview.ReviewCount);
        Assert.Equal(100, preview.BytesToMove); Assert.Equal(20, preview.BytesToTrash);
        Assert.Contains(preview.Items, i => i.SourcePath == move.FullPath && i.DestinationFolder == @"C:\Universidad\PDF");
        Assert.Contains(preview.Items, i => i.SourcePath == trash.FullPath && i.DestinationFolder == "Papelera de Windows");
        var model = new StarvingDisk.Views.PreviewWindowModel(preview, "Revisión", "", false);
        Assert.Equal("No medido", model.LiberableText);
    }
}
