using System.IO;
using System.Text.Json;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private async Task<(FileItem Source, FileItem Copy)> ExternalPair()
    {
        var source = CreateFile("incoming/local.txt", "same external content");
        var copy = CreateFile("outside/external.txt", "same external content");
        var report = await new CrossFolderDuplicateService().DetectAsync([source], [Path.GetDirectoryName(copy.FullPath)!]);
        Assert.Equal(1, report.ConfirmedGroupCount); Assert.NotNull(source.ExternalDuplicate);
        return (source, copy);
    }

    [Fact]
    public async Task ExternalComparisonUsesAnObservedReadOnlyReferenceWithoutAddingCleanupCandidates()
    {
        var (source, copy) = await ExternalPair();
        var row = new FileItemViewModel(source) { IsSelected = true };
        var inventory = new[] { row };
        var group = DuplicateComparisonViewModel.FindGroup(inventory, row);
        Assert.Equal(2, group.Count); Assert.Same(row, group[0]); Assert.Single(inventory);
        Assert.Equal(copy.FullPath, group[1].FullPath);
        Assert.True(group[1].Model.IsInventoryOnly); Assert.True(group[1].IsProtected);
        Assert.False(group[1].CanSelect); Assert.False(group[1].CanApply); Assert.False(group[1].IsSelected);
        Assert.Contains("externa", group[1].ComparisonLocationText);
        var before = (source.Hash, source.DuplicateGroupId, source.SuggestedAction, source.Reason);
        using var comparison = new DuplicateComparisonViewModel(inventory, row);
        Assert.Contains("referencia externa", comparison.Summary);
        await comparison.VerifyPairCommand.ExecuteAsync(null);
        Assert.Equal(DuplicatePairOutcome.Equal, comparison.VerificationResult!.Outcome);
        Assert.Equal(before, (source.Hash, source.DuplicateGroupId, source.SuggestedAction, source.Reason));
        Assert.True(row.IsSelected); Assert.Single(inventory);
        Assert.Equal("same external content", File.ReadAllText(copy.FullPath));
        Assert.Empty(DuplicateComparisonViewModel.FindGroup(inventory, new FileItemViewModel(source)));
    }

    [Fact]
    public async Task ExternalCopyChangesAndDisappearanceCannotReuseEarlierEquality()
    {
        var (source, copy) = await ExternalPair();
        var row = new FileItemViewModel(source);
        using var comparison = new DuplicateComparisonViewModel([row], row);
        await comparison.VerifyPairCommand.ExecuteAsync(null);
        Assert.Equal(DuplicatePairOutcome.Equal, comparison.VerificationResult!.Outcome);
        File.WriteAllText(copy.FullPath, "Xame external content"); File.SetLastWriteTimeUtc(copy.FullPath, copy.ModifiedUtc);
        await comparison.VerifyPairCommand.ExecuteAsync(null);
        Assert.Equal(DuplicatePairOutcome.Different, comparison.VerificationResult!.Outcome);
        File.Delete(copy.FullPath);
        await comparison.VerifyPairCommand.ExecuteAsync(null);
        Assert.Equal(DuplicatePairOutcome.Unavailable, comparison.VerificationResult!.Outcome);
        Assert.False(row.IsSelected);
    }

    [Fact]
    public async Task SourceIdentityFromExternalEvidenceIsEnforcedEvenWithoutInitialStorageMetadata()
    {
        var (source, _) = await ExternalPair();
        Assert.Null(source.StorageInfo);
        File.Move(source.FullPath, source.FullPath + ".held");
        File.WriteAllText(source.FullPath, "same external content");
        File.SetCreationTimeUtc(source.FullPath, source.CreatedUtc); File.SetLastWriteTimeUtc(source.FullPath, source.ModifiedUtc);
        var row = new FileItemViewModel(source);
        using var comparison = new DuplicateComparisonViewModel([row], row);
        await comparison.VerifyPairCommand.ExecuteAsync(null);
        Assert.Equal(DuplicatePairOutcome.Unavailable, comparison.VerificationResult!.Outcome);
        Assert.Contains("identidad", comparison.VerificationStatus);
    }

    [Fact]
    public async Task CrossSearchClearsOldExternalReferenceAndNeverExtractsAPathFromReasonText()
    {
        var (source, copy) = await ExternalPair();
        var row = new FileItemViewModel(source); Assert.True(row.CanCompareDuplicates);
        File.AppendAllText(copy.FullPath, " changed size");
        var report = await new CrossFolderDuplicateService().DetectAsync([source], [Path.GetDirectoryName(copy.FullPath)!]);
        Assert.Equal(0, report.ConfirmedGroupCount); Assert.Null(source.ExternalDuplicate);
        source.Hash = new string('a', 64); source.DuplicateGroupId = "cross-" + source.Hash;
        source.Reason = $"Contenido idéntico verificado en {copy.FullPath}. Revisa ambas ubicaciones antes de eliminar.";
        Assert.False(row.CanCompareDuplicates);
        Assert.Empty(DuplicateComparisonViewModel.FindGroup([row], row));
    }

    [Fact]
    public async Task ExternalEvidenceIsSessionOnlyAndCannotBeTransferredToAnotherSourcePath()
    {
        var (source, _) = await ExternalPair();
        var json = JsonSerializer.Serialize(source);
        Assert.DoesNotContain("ExternalDuplicate", json);
        var restored = JsonSerializer.Deserialize<FileItem>(json)!;
        Assert.Null(restored.ExternalDuplicate);
        Assert.False(new FileItemViewModel(restored).CanCompareDuplicates);
        var foreign = CreateFile("another.txt", "same external content");
        foreign.Hash = source.Hash; foreign.DuplicateGroupId = source.DuplicateGroupId; foreign.ExternalDuplicate = source.ExternalDuplicate;
        var foreignRow = new FileItemViewModel(foreign);
        Assert.False(foreignRow.CanCompareDuplicates);
        Assert.Empty(DuplicateComparisonViewModel.FindGroup([foreignRow], foreignRow));
    }

    [Fact]
    public async Task ExternalSearchExcludesEveryInventoryPathIncludingNonCandidates()
    {
        var source = CreateFile("incoming/local.txt", "same external content");
        var alreadyListed = CreateFile("outside/already-listed.txt", "same external content");
        alreadyListed.IsProtected = true;
        var report = await new CrossFolderDuplicateService().DetectAsync([source, alreadyListed], [Path.GetDirectoryName(alreadyListed.FullPath)!]);
        Assert.Equal(0, report.ConfirmedGroupCount);
        Assert.Null(source.ExternalDuplicate); Assert.Null(source.DuplicateGroupId);
    }
}
