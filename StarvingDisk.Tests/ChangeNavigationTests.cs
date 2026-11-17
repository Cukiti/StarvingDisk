using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class ChangeNavigationTests : IDisposable
{
    private const string Root = @"C:\Inventory";
    private readonly string _base = Path.Combine(Path.GetTempPath(), "StarvingDisk-ChangeNavigationTests");
    private readonly string _directory;
    public ChangeNavigationTests() { _directory = Path.Combine(_base, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_directory); }
    private static FileItem File(string relative, long size = 10) => new()
    {
        FullPath = Path.Combine(Root, relative), Name = Path.GetFileName(relative), Extension = ".txt", SizeBytes = size,
        ModifiedUtc = DateTime.UnixEpoch, IsInventoryOnly = true
    };
    private static ScanResult Scan(FileItem[] files, DateTime at) => new()
    { FolderPath = Root, Files = files, RootIdentity = new(1, 5, 0), CompletedUtc = at, IncludesSubfolders = true };
    private sealed class Reader : IFilePreviewService
    {
        public Task<FilePreviewResult> LoadAsync(FileItem file, CancellationToken token = default) =>
            Task.FromResult(new FilePreviewResult(FilePreviewKind.Text, "Prueba", file.Name));
    }
    [Fact]
    public async Task CurrentChangesNavigateWithTheirExactSnapshotAndMissingEntriesCannotNavigate()
    {
        var store = new ScanBaselineStore(_directory);
        var at = DateTime.UtcNow.AddMinutes(-1);
        await store.ObserveAsync(Scan([File("gone.txt"), File(@"Folder\modified.txt")], at));
        var scan = Scan([File("new.txt"), File(@"Folder\modified.txt", 20)], at.AddSeconds(1));
        using var vm = new ScanChangesViewModel(store);
        vm.Observe(scan); await vm.PendingLoad;
        var requests = new List<(ScanResult Scan, string Path)>();
        vm.NavigationRequested += (source, path) => requests.Add((source, path));
        foreach (var change in vm.Report.Changes)
        {
            Assert.Equal(change.HasCurrentFile, vm.InspectCommand.CanExecute(change));
            vm.InspectCommand.Execute(change);
        }
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => { Assert.Same(scan, request.Scan); Assert.Contains(scan.Files, f => f.FullPath == request.Path); });
        Assert.False(vm.InspectCommand.CanExecute(vm.Report.Changes.First(c => c.HasCurrentFile) with { }));
        var current = vm.Report.Changes.First(c => c.HasCurrentFile);
        vm.NavigationEnabled = false; vm.InspectCommand.Execute(current);
        Assert.Equal(2, requests.Count);
        vm.NavigationEnabled = true;
        vm.Reset(); Assert.False(vm.InspectCommand.CanExecute(current)); vm.InspectCommand.Execute(current);
        Assert.Equal(2, requests.Count);
    }
    [Fact]
    public async Task RootCaptionAndEquallyNamedFolderNavigateToDifferentInventoryLocations()
    {
        var store = new ScanBaselineStore(_directory); var at = DateTime.UtcNow.AddMinutes(-1);
        await store.ObserveAsync(Scan([], at));
        using var vm = new ScanChangesViewModel(store);
        vm.Observe(Scan([File("root.txt"), File(@"Archivos de esta carpeta\inside.txt")], at.AddSeconds(1))); await vm.PendingLoad;
        var paths = new List<string>(); vm.NavigationRequested += (_, path) => paths.Add(path);
        foreach (var growth in vm.Report.Growth) { Assert.True(vm.ExploreCommand.CanExecute(growth)); vm.ExploreCommand.Execute(growth); }
        Assert.Contains(Root, paths); Assert.Contains(Path.Combine(Root, "Archivos de esta carpeta"), paths);
        Assert.False(vm.ExploreCommand.CanExecute(new FolderGrowth("Foreign", 100) { InventoryPath = @"..\Outside" }));
        Assert.False(vm.ExploreCommand.CanExecute(vm.Report.Growth[0] with { InventoryPath = @"C:\Windows" }));
    }
    [Fact]
    public void DeepZeroByteFileIsVisibleWithBoundedPageAndRealBreadcrumbs()
    {
        var rows = Enumerable.Range(0, 250).Select(i => new FileItemViewModel(File(@"Family\Photos\f" + i + ".txt", i))).ToArray();
        using var map = new DiskMapViewModel(new Reader());
        map.Reload(rows, Root, null);
        Assert.True(map.TryNavigateTo(rows[0].FullPath));
        Assert.Same(rows[0], map.SelectedFile);
        Assert.True(map.ShowList);
        Assert.Equal(60, map.Nodes.Count);
        Assert.Contains(map.SelectedNode!, map.Nodes);
        Assert.Equal(3, map.Breadcrumbs.Count);
        Assert.DoesNotContain(map.Breadcrumbs, n => n.IsGroup);
        Assert.Equal(map.Current!.Bytes, map.Nodes.Sum(n => n.Bytes));
        Assert.Equal(250, map.Nodes.Sum(n => n.FileCount));
        Assert.All(rows, row => Assert.False(row.IsSelected));
        map.GoBackCommand.Execute(null);
        Assert.Equal(Path.Combine(Root, "Family"), map.CurrentPath);
        Assert.Null(map.SelectedFile);
    }
    [Fact]
    public void UnknownOrOutsidePathCannotReplaceAValidSelection()
    {
        var row = new FileItemViewModel(File(@"Folder\file.txt"));
        using var map = new DiskMapViewModel(new Reader()); map.Reload([row], Root, null);
        Assert.True(map.TryNavigateTo(row.FullPath));
        foreach (var path in new[] { @"C:\Inventory-other\outside.txt", @"C:\Windows", Root + @"\missing.txt", Root + @"\..\outside.txt", "relative.txt" })
            Assert.False(map.TryNavigateTo(path));
        Assert.Same(row, map.SelectedFile);
        Assert.True(map.TryNavigateTo(Root));
        Assert.Equal(Root, map.CurrentPath); Assert.Null(map.SelectedFile);
    }
    [Fact]
    public void IncludingARequestedFileNeverDuplicatesBytesOrExceedsThePageLimit()
    {
        var tree = DiskMapService.Build(Root, Enumerable.Range(0, 100).Select(i => File("f" + i + ".txt", i)));
        var small = tree.Children.Single(n => n.Bytes == 0);
        foreach (var limit in new[] { 2, 3, 60 })
        {
            var page = DiskMapService.GetPage(tree, limit, small);
            Assert.Equal(limit, page.Count); Assert.Contains(small, page);
            Assert.Equal(tree.Bytes, page.Sum(n => n.Bytes)); Assert.Equal(tree.FileCount, page.Sum(n => n.FileCount));
            Assert.DoesNotContain(small, page.Single(n => n.IsGroup).Children);
        }
    }
    public void Dispose()
    {
        if (Path.GetDirectoryName(Path.GetFullPath(_directory)) != Path.GetFullPath(_base) || !Guid.TryParseExact(Path.GetFileName(_directory), "N", out _)) throw new IOException("Fixture fuera de su raíz.");
        Directory.Delete(_directory, recursive: true);
    }
}
