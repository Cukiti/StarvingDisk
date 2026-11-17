using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void ReviewLaterPersistsAndBlocksRawActionsEvenUsingAnOlderSnapshot()
    {
        var file = CreateFile("pending.pdf");
        file.SuggestedAction = SuggestedAction.MoveToDocuments;
        var preferences = PreferenceStore();
        preferences.Set(file.FullPath, FileDecision.ReviewLater);
        var actions = new FileActionService(_store, preferences);
        Assert.Equal(FileDecision.ReviewLater, PreferenceStore().Load()[file.FullPath]);
        Assert.Throws<InvalidOperationException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "destination")));
        Assert.Throws<InvalidOperationException>(() => actions.ApplySuggestion(file));
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(file.FullPath));
        FileDecisionService.Apply([file], preferences.Load());
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.False(new FileItemViewModel(file).CanSelect);
        Assert.Equal(ReviewPriority.Uncertain, file.ReviewPriority);
        Assert.True(FileReviewFilter.Matches(file, FileCategory.All, null, null, decision: FileDecision.ReviewLater));
        Assert.False(FileReviewFilter.Matches(file, FileCategory.All, null, null, decision: FileDecision.Keep));
        Assert.True(File.Exists(file.FullPath)); Assert.Equal(0, actions.UndoCount);
        preferences.Set(file.FullPath, FileDecision.None);
        var moved = actions.MoveFile(file.FullPath, Path.Combine(_root, "destination"));
        Assert.True(File.Exists(moved.ResultPath));
    }

    [Fact]
    public void ReviewLaterBlocksUndoAndProtectedDestinationWithoutLosingTheUndoEntry()
    {
        var file = CreateFile("pending.pdf");
        var preferences = PreferenceStore();
        var actions = new FileActionService(_store, preferences);
        var moved = actions.MoveFile(file.FullPath, Path.Combine(_root, "destination"));
        preferences.Set(moved.ResultPath, FileDecision.ReviewLater);
        Assert.Throws<InvalidOperationException>(() => actions.UndoLast());
        Assert.Equal(1, actions.UndoCount);
        preferences.Set(moved.ResultPath, FileDecision.None);
        actions.UndoLast();
        var target = Path.Combine(_root, "new", file.Name);
        preferences.Set(target, FileDecision.ReviewLater);
        Assert.Throws<InvalidOperationException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "new")));
        Assert.True(File.Exists(file.FullPath));
    }
}
