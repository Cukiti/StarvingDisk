using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private Task<ScanResult> Inventory(ScanOptions? options = null, CancellationToken token = default,
        ScanPauseController? pause = null) => new FileScanService().ScanAsync(_root,
        cancellationToken: token, scanOptions: options ?? new ScanOptions { IncludeSubfolders = true }, pauseController: pause);

    [Fact]
    public async Task ScanCapturesTheLastAccessAttributeSeparatelyFromLastWrite()
    {
        var fixture = CreateFile("registros/archivo.txt", "datos de prueba");
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(fixture.FullPath, now.AddDays(-4));
        File.SetLastAccessTimeUtc(fixture.FullPath, now.AddDays(-120));
        var expectedWrite = File.GetLastWriteTimeUtc(fixture.FullPath);
        var expectedAccess = File.GetLastAccessTimeUtc(fixture.FullPath);

        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == fixture.FullPath);
        Assert.Equal(expectedWrite, file.ModifiedUtc);
        Assert.Equal(expectedAccess, file.AccessedUtc);
        Assert.True(FileListOrdering.MatchesDate(file, FileDateFilter.Accessed90, now));
        Assert.False(FileListOrdering.MatchesDate(file, FileDateFilter.Modified90, now));
        Assert.Contains("Último acceso registrado", new FileItemViewModel(file).FileDatesText);
    }

    [Fact]
    public async Task DefaultScanStaysAtFirstLevel()
    {
        var rootFile = CreateFile("raiz.pdf");
        CreateFile("Universidad/Curso/trabajo.docx");
        var result = await new FileScanService().ScanAsync(_root);
        Assert.Contains(result.Files, f => f.FullPath == rootFile.FullPath);
        Assert.DoesNotContain(result.Files, f => f.Name == "trabajo.docx");
        Assert.False(result.IncludesSubfolders);
        Assert.All(result.Files, f => Assert.False(f.IsInventoryOnly));
        Assert.False(result.IsPartial);
    }

    [Fact]
    public async Task RecursiveInventoryPreservesRelativePathsAndGroupsByTopFolder()
    {
        CreateFile("Universidad/Curso/tesis.docx", "AAAA");
        CreateFile("Universidad/Notas/apuntes.pdf", "BBBBBB");
        CreateFile("Familia/foto.jpg", "CCCCCCCC");
        CreateFile("archivo.txt", "D");
        var result = await Inventory();
        Assert.Contains(result.Files, f => f.RelativePath == Path.Combine("Universidad", "Curso", "tesis.docx"));
        var university = Assert.Single(result.FolderUsages, f => f.RelativePath == "Universidad");
        Assert.Equal(2, university.FileCount);
        Assert.Equal(10, university.Bytes);
        Assert.Equal(result.TotalBytes, result.FolderUsages.Sum(f => f.Bytes));
        Assert.Equal(result.TotalFiles, result.FolderUsages.Sum(f => f.FileCount));
        Assert.True(result.IncludesSubfolders);
        Assert.All(result.Files, f => Assert.False(f.IsInventoryOnly));
        Assert.False(result.IsPartial);
    }

    [Fact]
    public async Task ProtectedTreesArePrunedAndReportedAsRoutesRatherThanEstimatedFileCounts()
    {
        CreateFile("AppData/config.db");
        CreateFile("AppData/Proyecto/no-leer.pdf");
        var visible = CreateFile("Universidad/tesis.pdf");
        var result = await Inventory();
        Assert.DoesNotContain(result.Files, f => f.RelativePath.StartsWith("AppData"));
        Assert.Contains(result.Files, f => f.FullPath == visible.FullPath);
        Assert.Equal(1, result.ProtectedSkippedCount);
        Assert.Contains(result.Issues, i => i.Kind == ScanIssueKind.Protected && i.Path.EndsWith("AppData"));
        Assert.True(result.IsPartial);
        Assert.Equal("contenido de prueba", File.ReadAllText(visible.FullPath));
    }

    [Fact]
    public async Task SelectingProtectedRootProducesAnHonestEmptyPartialResult()
    {
        var file = CreateFile("AppData/config.db");
        var result = await new FileScanService().ScanAsync(Path.GetDirectoryName(file.FullPath)!,
            scanOptions: new ScanOptions { IncludeSubfolders = true });
        Assert.Empty(result.Files);
        Assert.True(result.IsPartial);
        Assert.Equal(0, result.VisitedDirectories);
        Assert.Equal(1, result.ProtectedSkippedCount);
        Assert.Empty(result.FolderUsages);
    }

    [Fact]
    public async Task FileLimitReturnsPartialResultWithoutPretendingToHaveCompleted()
    {
        for (var i = 0; i < 8; i++) CreateFile($"archivo{i}.txt");
        var result = await Inventory(new ScanOptions { IncludeSubfolders = true, MaxFiles = 3 });
        Assert.Equal(3, result.TotalFiles);
        Assert.NotNull(result.StopReason);
        Assert.True(result.IsPartial);
        Assert.Contains(result.Issues, i => i.Kind == ScanIssueKind.ResourceLimit);
        Assert.Equal(result.TotalBytes, result.FolderUsages.Sum(f => f.Bytes));
    }

    [Fact]
    public async Task ExactFileLimitDoesNotInventTruncation()
    {
        var file = CreateFile("exact-limit/archivo.txt");
        CreateFile("exact-limit/segundo.txt");
        // Keep the boundary independent of settings, backups and lock files in the fixture root.
        var result = await new FileScanService().ScanAsync(Path.GetDirectoryName(file.FullPath)!, scanOptions: new ScanOptions { MaxFiles = 2 });
        Assert.Equal(2, result.TotalFiles);
        Assert.Null(result.StopReason);
        Assert.False(result.IsPartial);
    }

    [Fact]
    public async Task DepthLimitReportsUnvisitedSubtrees()
    {
        CreateFile("Curso/a.txt");
        CreateFile("Curso/Proyecto/b.txt");
        var result = await Inventory(new ScanOptions { IncludeSubfolders = true, MaxDepth = 1 });
        Assert.Contains(result.Files, f => f.Name == "a.txt");
        Assert.DoesNotContain(result.Files, f => f.Name == "b.txt");
        Assert.Equal(1, result.DepthLimitedCount);
        Assert.True(result.IsPartial);
        Assert.Contains(result.Issues, i => i.Kind == ScanIssueKind.DepthLimit);
    }

    [Fact]
    public async Task DirectoryLimitBoundsTraversalAndReportsPartialCoverage()
    {
        CreateFile("A/a.txt");
        CreateFile("B/b.txt");
        var result = await Inventory(new ScanOptions { IncludeSubfolders = true, MaxDirectories = 1 });
        Assert.Equal(1, result.VisitedDirectories);
        Assert.True(result.IsPartial);
        Assert.NotNull(result.StopReason);
    }

    [Fact]
    public async Task ActiveTimeLimitReturnsPartialCoverage()
    {
        var result = await Inventory(new ScanOptions { IncludeSubfolders = true, TimeBudget = TimeSpan.FromTicks(1) });
        Assert.True(result.IsPartial);
        Assert.NotNull(result.StopReason);
    }

    [Fact]
    public async Task PreCancelledScanDoesNotPublishACompletedResult()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Inventory(token: cts.Token));
    }

    [Fact]
    public async Task PausedScanCanBeCancelledWithoutResuming()
    {
        using var pause = new ScanPauseController();
        pause.Pause();
        using var cts = new CancellationTokenSource();
        var task = Inventory(token: cts.Token, pause: pause);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task PausedScanResumesAndFinishes()
    {
        var file = CreateFile("Universidad/tesis.pdf");
        using var pause = new ScanPauseController();
        pause.Pause();
        var task = Inventory(pause: pause);
        Assert.True(pause.IsPaused);
        Assert.False(task.IsCompleted);
        pause.Resume();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(result.Files, f => f.FullPath == file.FullPath);
    }

    [Fact]
    public async Task IssueSamplesAreBoundedWhileTotalCountRemainsAccurate()
    {
        for (var i = 0; i < 110; i++)
            CreateFile($"Carpeta{i}/AppData/perfil.db");
        var result = await Inventory();
        Assert.Equal(110, result.ProtectedSkippedCount);
        Assert.Equal(110, result.TotalIssueCount);
        Assert.Equal(100, result.Issues.Count);
    }

    [Fact]
    public async Task RecursiveInventorySupportsExplicitReviewedMoves()
    {
        var original = CreateFile("tesis.pdf");
        var result = await Inventory();
        var file = Assert.Single(result.Files, f => f.FullPath == original.FullPath);
        new ClassificationService().Classify([file]);
        Assert.Equal(1, new DocumentOrganizerService().PrepareFolderOrganization([file], _root));
        file.IsSafeSuggestion = false;
        var viewModel = new FileItemViewModel(file);
        Assert.False(viewModel.IsSelected);
        Assert.True(viewModel.CanSelect);
        Assert.True(viewModel.CanApply);
        var preview = new ImpactPreviewService().Build([file], safeOnly: false);
        Assert.Equal(1, preview.MoveCount);
        Assert.Equal(0, preview.TrashCount);
        Assert.True(File.Exists(original.FullPath));
        var actions = new FileActionService(_store);
        var moved = actions.ApplySuggestion(file);
        Assert.False(File.Exists(original.FullPath));
        Assert.Equal("contenido de prueba", File.ReadAllText(moved.ResultPath));
        actions.UndoLast();
        Assert.True(File.Exists(original.FullPath));
    }

    [Fact]
    public async Task UnreadableDirectoryIsReportedAndSiblingsAreStillScanned()
    {
        var hidden = CreateFile("Restringida/no-leer.txt");
        var visible = CreateFile("Visible/si-leer.txt");
        var directory = new DirectoryInfo(Path.GetDirectoryName(hidden.FullPath)!);
        var originalAcl = directory.GetAccessControl(AccessControlSections.Access);
        var deniedAcl = directory.GetAccessControl(AccessControlSections.Access);
        deniedAcl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.ListDirectory, AccessControlType.Deny));
        try
        {
            directory.SetAccessControl(deniedAcl);
            var result = await Inventory();
            Assert.True(result.IsPartial);
            Assert.Equal(1, result.UnreadableCount);
            Assert.DoesNotContain(result.Files, f => f.FullPath == hidden.FullPath);
            Assert.Contains(result.Files, f => f.FullPath == visible.FullPath);
        }
        finally
        {
            var restored = new DirectorySecurity();
            restored.SetSecurityDescriptorBinaryForm(originalAcl.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            directory.SetAccessControl(restored);
        }
    }

    [Fact]
    public async Task VolumeMetricsAreIndependentFromAnalyzedBytes()
    {
        CreateFile("pequeno.txt", "X");
        var result = await Inventory();
        Assert.NotNull(result.VolumeTotalBytes);
        Assert.True(result.VolumeTotalBytes > result.TotalBytes);
        Assert.True(result.VolumeUsedBytes >= 0);
        Assert.True(result.VolumeAvailableBytes >= 0);
    }

    [Fact]
    public async Task RecursiveScanDoesNotFollowJunctionCycles()
    {
        CreateFile("Real/a.txt");
        var junction = Path.Combine(_root, "Real", "volver");
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe", Arguments = $"/c mklink /J \"{junction}\" \"{_root}\"",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        try
        {
            Assert.False(MountedVolumes.IsFolderMount(_root));
            Assert.False(MountedVolumes.IsFolderMount(junction));
            Assert.DoesNotContain(MountedVolumes.EnumerateFolderOnlyMounts(), path =>
                string.Equals(Path.TrimEndingDirectorySeparator(path), junction, StringComparison.OrdinalIgnoreCase));
            var result = await Inventory().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, result.VisitedDirectories);
            Assert.Equal(1, result.ProtectedSkippedCount);
            Assert.Null(result.StopReason);
            Assert.Single(result.Files, f => f.Name == "a.txt");
        }
        finally { Directory.Delete(junction); }
    }

    [Fact]
    public async Task InvalidLimitsAreRejectedBeforeTraversal()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Inventory(new ScanOptions { MaxFiles = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Inventory(new ScanOptions { MaxDepth = -1 }));
    }

    [Fact]
    public async Task ScanViewModelConnectsInventoryCoverageAndFolderDrillDown()
    {
        var file = CreateFile("Universidad/tesis.pdf");
        CreateFile("AppData/perfil.db");
        _store.Save(new AppSettings
        {
            ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false, Rules = []
        });
        var vm = new ScanViewModel(new FileScanService(), new ClassificationService(),
            new DuplicateDetectionService(), new CrossFolderDuplicateService(), new InstalledSoftwareService(),
            new LocalOcrService(), new ProtectionService(), _store);
        vm.SelectFolder(_root);
        vm.IncludeSubfolders = true;
        await vm.ScanAsync();
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanPause);
        Assert.False(vm.IsPaused);
        Assert.NotNull(vm.LastResult);
        Assert.True(vm.LastResult.IncludesSubfolders);
        Assert.Contains("cobertura parcial", vm.CoverageText);
        Assert.Contains("1 rutas protegidas", vm.OmissionText);
        Assert.Contains(vm.LargestFolders, f => f.Name == "Universidad");
        await vm.AnalyzeFolderCommand.ExecuteAsync(Path.GetDirectoryName(file.FullPath)!);
        Assert.False(vm.IncludeSubfolders);
        Assert.NotNull(vm.LastResult);
        Assert.False(vm.LastResult.IncludesSubfolders);
        Assert.All(vm.LastResult.Files, f => Assert.False(f.IsInventoryOnly));
        Assert.Single(vm.LastResult.Files);
        Assert.True(File.Exists(file.FullPath));
    }
}
