using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public async Task DuplicateRemovalStopsIfTheRetainedFileDisappearsAfterReview()
    {
        var (candidate, kept) = await DetectRemovalPair();
        var row = new FileItemViewModel(candidate) { IsSelected = true };
        using var selection = new ManualSelection([row]);
        var saved = Path.Combine(_root, "conservado-fuera-del-plan.txt");
        var context = ManualTrashContext(preview =>
        {
            Assert.Equal(kept.FullPath, Assert.Single(preview.Items).RetainedPath);
            File.Move(kept.FullPath, saved);
            return true;
        });

        await context.View.TrashSelectedCommand.ExecuteAsync(null);
        var report = context.View.LastReport!;
        Assert.Equal(0, report.Trashed);
        Assert.Contains("copia que se iba a conservar", Assert.Single(report.Failures).Reason);
        Assert.Equal("contenido duplicado", File.ReadAllText(candidate.FullPath));
        Assert.Equal("contenido duplicado", File.ReadAllText(saved));
        Assert.Equal(0, context.Actions.UndoCount);
    }

    [Fact]
    public async Task DuplicateRemovalPreservesDifferentAlternateDataStreams()
    {
        var (candidate, kept) = await DetectRemovalPair("primero", "segundo");
        var actions = JournalActions();
        var error = Assert.Throws<IOException>(() => actions.ApplySuggestion(candidate));
        Assert.Contains("flujos adicionales", error.Message);
        Assert.Equal("primero", File.ReadAllText(candidate.FullPath + ":prueba"));
        Assert.Equal("segundo", File.ReadAllText(kept.FullPath + ":prueba"));
        Assert.Equal(0, actions.UndoCount);
    }

    [Fact]
    public async Task VerifiedDuplicateCanBeRecycledAndRestoredWithItsAlternateStream()
    {
        var (candidate, kept) = await DetectRemovalPair("iguales", "iguales");
        var row = new FileItemViewModel(candidate);
        using var selection = new ManualSelection([row]);
        var context = ManualTrashContext(preview => Assert.Single(preview.Items).RetainedPath == kept.FullPath);
        try
        {
            await context.View.TrashFileCommand.ExecuteAsync(row);
            Assert.Equal(1, context.View.LastReport!.Trashed);
            Assert.False(File.Exists(candidate.FullPath));
            Assert.Equal("iguales", File.ReadAllText(kept.FullPath + ":prueba"));
        }
        finally { if (context.Actions.CanUndo) context.Actions.UndoLast(); }
        Assert.Equal("contenido duplicado", File.ReadAllText(candidate.FullPath));
        Assert.Equal("iguales", File.ReadAllText(candidate.FullPath + ":prueba"));
    }

    [Fact]
    public async Task DuplicateBatchCannotRemoveItsRetainedCopy()
    {
        var (candidate, kept) = await DetectRemovalPair();
        var selected = new[] { new FileItemViewModel(candidate) { IsSelected = true }, new FileItemViewModel(kept) { IsSelected = true } };
        using var selection = new ManualSelection(selected.ToList());
        var context = ManualTrashContext(_ => throw new InvalidOperationException("La selección debe bloquearse antes de la confirmación."));
        await context.View.TrashSelectedCommand.ExecuteAsync(null);
        Assert.Null(context.View.LastReport);
        Assert.True(File.Exists(candidate.FullPath));
        Assert.True(File.Exists(kept.FullPath));
        Assert.Equal(0, context.Actions.UndoCount);
    }

    private async Task<(FileItem Candidate, FileItem Retained)> DetectRemovalPair(string? candidateStream = null, string? retainedStream = null)
    {
        var duplicate = CreateFile("anterior.txt", "contenido duplicado");
        var keeper = CreateFile("actual.txt", "contenido duplicado");
        if (candidateStream is not null) File.WriteAllText(duplicate.FullPath + ":prueba", candidateStream);
        if (retainedStream is not null) File.WriteAllText(keeper.FullPath + ":prueba", retainedStream);
        var time = DateTime.UtcNow.AddDays(-30);
        File.SetLastWriteTimeUtc(duplicate.FullPath, time.AddDays(-1));
        File.SetLastWriteTimeUtc(keeper.FullPath, time);
        var files = (await Inventory()).Files.ToList();
        await new DuplicateDetectionService().DetectAsync(files);
        var candidate = Assert.Single(files, file => file.SuggestedAction == SuggestedAction.KeepNewestDuplicate);
        var retained = Assert.Single(files, file => file.IsDuplicateKeeper);
        Assert.Equal(retained.FullPath, candidate.DuplicateToRetain?.Path);
        return (candidate, retained);
    }
}
