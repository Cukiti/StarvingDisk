using System.IO;
using System.Text.Json.Nodes;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class ScanBaselineTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "StarvingDisk-BaselineTests");
    private readonly string _directory;
    private DateTime _clock = DateTime.UtcNow.AddMinutes(-2);
    public ScanBaselineTests() { _directory = Path.Combine(_base, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_directory); }
    private ScanBaselineStore Store() => new(_directory);
    private ScanResult Scan(string[] names, long[]? bytes = null, bool recursive = false, bool partial = false, ulong rootId = 5, string root = @"C:\Observed")
    {
        _clock = _clock.AddSeconds(1);
        return new()
        {
            FolderPath = root, IncludesSubfolders = recursive, StopReason = partial ? "límite de prueba" : null,
            RootIdentity = rootId == 0 ? null : new FileIdentity(1, rootId, 0), CompletedUtc = _clock,
            Files = names.Select((name, index) => new FileItem
            {
                FullPath = Path.Combine(root, name), Name = Path.GetFileName(name), Extension = ".txt", SizeBytes = bytes?[index] ?? 10,
                ModifiedUtc = DateTime.UnixEpoch.AddDays(1000), StorageInfo = new(new FileIdentity(1, (ulong)index + 10, 0), null, 1, null)
            }).ToArray()
        };
    }
    [Fact]
    public async Task PersistsAndFindsAddedChangedMissingAndFolderGrowthAcrossInstances()
    {
        Assert.False((await Store().ObserveAsync(Scan([@"Docs\a.txt", @"Other\gone.txt"], [10, 30], recursive: true))).Compared);
        var report = await Store().ObserveAsync(Scan([@"Docs\a.txt", @"Docs\new.txt"], [20, 50], recursive: true));
        Assert.True(report.Compared);
        Assert.Equal(1, report.Added); Assert.Equal(1, report.Modified); Assert.Equal(1, report.NotSeen);
        Assert.Equal(30, report.LogicalDelta);
        Assert.Equal(60, Assert.Single(report.Growth).AddedLogicalBytes);
        Assert.Contains(report.Changes, c => c.Kind == ScanChangeKind.NotSeen && c.RelativePath == @"Other\gone.txt");
        var again = await Store().ObserveAsync(Scan([@"Docs\a.txt", @"Docs\new.txt"], [20, 50], recursive: true));
        Assert.Empty(again.Changes);
        Assert.True(again.Compared);
    }
    [Fact]
    public async Task PartialScanPreservesPreviousReferenceAndDoesNotInferAbsences()
    {
        await Store().ObserveAsync(Scan(["keep.txt", "gone.txt"]));
        var path = Directory.GetFiles(_directory, "*.json").Single(); var saved = File.ReadAllText(path);
        var partial = await Store().ObserveAsync(Scan([], partial: true));
        Assert.False(partial.Compared); Assert.Equal(0, partial.NotSeen);
        Assert.Equal(saved, File.ReadAllText(path));
        Assert.Equal(1, (await Store().ObserveAsync(Scan(["keep.txt"]))).NotSeen);
    }
    [Fact]
    public async Task ScopeAndFolderIdentitiesNeverMix()
    {
        await Store().ObserveAsync(Scan(["a.txt"]));
        Assert.False((await Store().ObserveAsync(Scan(["a.txt"], recursive: true))).Compared);
        Assert.False((await Store().ObserveAsync(Scan([], rootId: 6))).Compared);
        Assert.True((await Store().ObserveAsync(Scan([], rootId: 6))).Compared);
        Assert.False((await Store().ObserveAsync(Scan(["other.txt"], root: @"C:\Other"))).Compared);
    }
    [Fact]
    public async Task UnknownDirectoryIdentityCannotAdvanceAnExistingReference()
    {
        await Store().ObserveAsync(Scan(["a.txt"]));
        Assert.False((await Store().ObserveAsync(Scan([], rootId: 0))).Compared);
        Assert.Equal(1, (await Store().ObserveAsync(Scan([]))).NotSeen);
    }
    [Fact]
    public async Task OldResultCannotReplaceANewerReference()
    {
        var old = Scan(["old.txt"]); var recent = Scan(["recent.txt"]);
        await Store().ObserveAsync(recent);
        Assert.False((await Store().ObserveAsync(old)).Compared);
        Assert.Empty((await Store().ObserveAsync(Scan(["recent.txt"]))).Changes);
    }
    [Fact]
    public async Task ForgetRemovesOnlyThisScopeAndItsBackup()
    {
        await Store().ObserveAsync(Scan(["a.txt"])); await Store().ObserveAsync(Scan(["b.txt"]));
        await Store().ObserveAsync(Scan(["a.txt"], recursive: true));
        Assert.Single(Directory.GetFiles(_directory, "*.bak"));
        await Store().ForgetAsync(@"C:\Observed", false);
        Assert.Empty(Directory.GetFiles(_directory, "*.bak"));
        Assert.Single(Directory.GetFiles(_directory, "*.json"));
        Assert.True((await Store().ObserveAsync(Scan(["a.txt"], recursive: true))).Compared);
        Assert.False((await Store().ObserveAsync(Scan(["new.txt"]))).Compared);
    }
    [Theory]
    [InlineData("malformed")]
    [InlineData("foreign-root")]
    [InlineData("version")]
    [InlineData("missing-field")]
    [InlineData("duplicate-path")]
    [InlineData("traversal")]
    [InlineData("oversized")]
    public async Task InvalidReferenceIsPreservedInsteadOfBeingReplaced(string kind)
    {
        await Store().ObserveAsync(Scan(["a.txt"]));
        var path = Directory.GetFiles(_directory, "*.json").Single();
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        switch (kind)
        {
            case "foreign-root": json["Root"] = @"C:\Foreign"; break;
            case "version": json["Version"] = 9; break;
            case "missing-field": json.Remove("RootIdentity"); break;
            case "duplicate-path": json["Files"]!.AsArray().Add(json["Files"]![0]!.DeepClone()); break;
            case "traversal": json["Files"]![0]!["Path"] = @"..\outside.txt"; break;
        }
        File.WriteAllText(path, kind == "malformed" ? "{broken" : json.ToJsonString());
        if (kind == "oversized") { using var file = new FileStream(path, FileMode.Open, FileAccess.Write); file.SetLength(16 * 1024 * 1024 + 1); }
        var saved = File.ReadAllBytes(path);
        var error = await Record.ExceptionAsync(() => Store().ObserveAsync(Scan(["b.txt"])));
        Assert.True(error is IOException or InvalidDataException or System.Text.Json.JsonException, error?.ToString());
        Assert.Equal(saved, File.ReadAllBytes(path));
    }
    [Fact]
    public async Task CancellationBeforeWorkDoesNotCreateAReference()
    {
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().ObserveAsync(Scan(["a.txt"]), canceled.Token));
        Assert.Empty(Directory.GetFiles(_directory));
    }
    [Fact]
    public async Task BoundedChangesKeepTotalCountsAndOnlyLargestSamples()
    {
        await Store().ObserveAsync(Scan([]));
        var report = await Store().ObserveAsync(Scan(Enumerable.Range(0, 250).Select(i => "new" + i + ".txt").ToArray(), Enumerable.Range(1, 250).Select(i => (long)i).ToArray()));
        Assert.Equal(250, report.Added); Assert.Equal(200, report.Changes.Count);
        Assert.Equal(250, report.Changes[0].CurrentBytes);
    }
    [Fact]
    public async Task FixedDesktopConfigurationExclusionDoesNotDisableComparison()
    {
        await Store().ObserveAsync(Scan(["a.txt"]));
        var source = Scan(["b.txt"]);
        var withConfiguration = new ScanResult { FolderPath = source.FolderPath, Files = source.Files, RootIdentity = source.RootIdentity,
            CompletedUtc = source.CompletedUtc, ProtectedSkippedCount = 1, TotalIssueCount = 1,
            Issues = [new(Path.Combine(source.FolderPath, "desktop.ini"), ScanIssueKind.Protected, "Configuración de carpeta de Windows")] };
        var report = await Store().ObserveAsync(withConfiguration);
        Assert.True(report.Compared); Assert.Equal(1, report.Added); Assert.Equal(1, report.NotSeen);
        Assert.Contains("desktop.ini", report.Status);
        Assert.Empty((await Store().ObserveAsync(Scan(["b.txt"]))).Changes);
    }
    [Fact]
    public async Task OtherProtectedExclusionsCannotAdvanceTheReference()
    {
        await Store().ObserveAsync(Scan(["a.txt"]));
        var source = Scan([]);
        var partial = new ScanResult { FolderPath = source.FolderPath, Files = source.Files, RootIdentity = source.RootIdentity,
            CompletedUtc = source.CompletedUtc, ProtectedSkippedCount = 1, TotalIssueCount = 1,
            Issues = [new(Path.Combine(source.FolderPath, "private.txt"), ScanIssueKind.Protected, "No se pudo verificar la seguridad de la ruta")] };
        Assert.False((await Store().ObserveAsync(partial)).Compared);
        Assert.Empty((await Store().ObserveAsync(Scan(["a.txt"]))).Changes);
    }
    [Fact]
    public async Task RootFilesDoNotMergeWithAFolderWhoseNameMatchesTheRootCaption()
    {
        await Store().ObserveAsync(Scan([], recursive: true));
        var report = await Store().ObserveAsync(Scan(["a.txt", @"Archivos de esta carpeta\b.txt"], [10, 20], recursive: true));
        Assert.Equal(2, report.Growth.Count);
        Assert.Contains(report.Growth, g => g.RelativePath == "Archivos de esta carpeta" && g.AddedLogicalBytes == 10);
        Assert.Contains(report.Growth, g => g.RelativePath == @"Archivos de esta carpeta\" && g.AddedLogicalBytes == 20);
    }
    [Fact]
    public async Task RootLimitDoesNotEvictOlderReferences()
    {
        for (var i = 0; i < 20; i++) await Store().ObserveAsync(Scan([], root: @"C:\Observed" + i));
        var report = await Store().ObserveAsync(Scan([], root: @"C:\Extra"));
        Assert.Contains("límite", report.Status);
        Assert.Equal(20, Directory.GetFiles(_directory, "*.json").Length);
    }
    [Fact]
    public async Task MetadataBudgetDoesNotGrowWithoutBound()
    {
        for (var i = 0; i < 4; i++)
        { using var file = new FileStream(Path.Combine(_directory, "retained" + i + ".json"), FileMode.CreateNew, FileAccess.Write); file.SetLength(16 * 1024 * 1024); }
        var report = await Store().ObserveAsync(Scan([]));
        Assert.Contains("límite local", report.Status);
        Assert.Equal(4, Directory.GetFiles(_directory, "*.json").Length);
    }
    [Fact]
    public async Task DamagedReferenceIsReportedByViewModelWithoutReplacingIt()
    {
        await Store().ObserveAsync(Scan(["a.txt"]));
        var path = Directory.GetFiles(_directory, "*.json").Single(); File.WriteAllText(path, "{broken");
        using var vm = new ScanChangesViewModel(Store());
        vm.Observe(Scan(["b.txt"])); await vm.PendingLoad;
        Assert.False(vm.Report.Compared); Assert.False(vm.IsBusy);
        Assert.Contains("conservan", vm.Report.Status);
        Assert.Equal("{broken", File.ReadAllText(path));
    }
    [Fact]
    public async Task ViewModelShowsFirstReferenceThenChangesAndCanForget()
    {
        using var vm = new ScanChangesViewModel(Store());
        vm.Observe(Scan(["a.txt"])); await vm.PendingLoad;
        Assert.False(vm.Report.Compared);
        vm.Observe(Scan(["b.txt"])); await vm.PendingLoad;
        Assert.Equal(1, vm.Report.Added); Assert.Equal(1, vm.Report.NotSeen);
        Assert.True(vm.HasChanges); Assert.False(vm.IsBusy);
        await vm.ForgetCommand.ExecuteAsync(null);
        Assert.False(vm.Report.Compared);
        Assert.Empty(Directory.GetFiles(_directory, "*.json"));
        vm.Reset(); Assert.False(vm.ForgetCommand.CanExecute(null));
    }
    public void Dispose()
    {
        if (Path.GetDirectoryName(Path.GetFullPath(_directory)) != Path.GetFullPath(_base) || !Guid.TryParseExact(Path.GetFileName(_directory), "N", out _)) throw new IOException("Fixture fuera de su raíz.");
        Directory.Delete(_directory, recursive: true);
    }
}
