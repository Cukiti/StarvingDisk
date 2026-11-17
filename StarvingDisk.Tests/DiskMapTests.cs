using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class DiskMapTests
{
    private const string Root = @"C:\Inventory";
    private static FileItem File(string path, long bytes) => new()
    {
        FullPath = path, Name = Path.GetFileName(path), Extension = Path.GetExtension(path), SizeBytes = bytes,
        IsInventoryOnly = true, ModifiedUtc = new DateTime(2026, 1, 1)
    };

    [Fact]
    public void HierarchyCountsEachFileOnceAndRejectsPathsOutsideTheRoot()
    {
        var tree = DiskMapService.Build(Root,
        [ File(Root + @"\a.txt", 10), File(Root + @"\A.TXT", 10), File(Root + @"\Family\Photos\p.jpg", 30),
          File(Root + @"\Family\empty.txt", 0), File(@"C:\Inventory-Other\outside.txt", 900), File(Root + @"\..\outside.txt", 800) ]);
        Assert.Equal(40, tree.Bytes); Assert.Equal(3, tree.FileCount);
        var family = Assert.Single(tree.Children, n => n.Name == "Family");
        Assert.Equal(30, family.Bytes); Assert.Equal(2, family.FileCount);
        Assert.Equal(0, Assert.Single(family.Children, n => n.Name == "empty.txt").Bytes);
        Assert.Equal(30, Assert.Single(Assert.Single(family.Children, n => n.Name == "Photos").Children).Bytes);
    }

    [Fact]
    public void GroupingBoundsRenderingWithoutLosingBytesOrFiles()
    {
        var root = DiskMapService.Build(Root, Enumerable.Range(0, 250).Select(i => File($@"{Root}\f{i}.bin", i)));
        var page = DiskMapService.GetPage(root);
        Assert.Equal(60, page.Count);
        Assert.Equal(root.Bytes, page.Sum(n => n.Bytes));
        Assert.Equal(root.FileCount, page.Sum(n => n.FileCount));
        var group = Assert.Single(page, n => n.IsGroup);
        Assert.Equal(191, group.Children.Count);
        Assert.Equal(group.Bytes, DiskMapService.GetPage(group).Sum(n => n.Bytes));
    }

    [Fact]
    public void RectangleAreaIsProportionalAndDoesNotOverlap()
    {
        long[] weights = [51, 25, 17, 6, 1, 0];
        var layout = TreemapLayout.Calculate(weights, 800, 400);
        Assert.Equal(5, layout.Count);
        foreach (var r in layout)
        {
            Assert.InRange(r.X, 0, 800); Assert.InRange(r.Y, 0, 400);
            Assert.True(r.X + r.Width <= 800.000001 && r.Y + r.Height <= 400.000001);
            Assert.Equal(weights[r.Index] * 3200d, r.Width * r.Height, 6);
            foreach (var other in layout.Where(o => o.Index > r.Index))
                Assert.True(Math.Min(r.X + r.Width, other.X + other.Width) - Math.Max(r.X, other.X) < 0.000001 ||
                    Math.Min(r.Y + r.Height, other.Y + other.Height) - Math.Max(r.Y, other.Y) < 0.000001);
        }
        Assert.Equal(320000d, layout.Sum(r => r.Width * r.Height), 6);
    }

    [Fact]
    public void EmptyInvalidAndExtremeWeightsNeverInventSpaceOrProduceNaN()
    {
        Assert.Empty(TreemapLayout.Calculate([0, -5], 600, 300));
        Assert.Empty(TreemapLayout.Calculate([10], double.NaN, 10));
        var layout = TreemapLayout.Calculate([long.MaxValue, long.MaxValue, 1, 0], 600, 300);
        Assert.All(layout, r => Assert.True(double.IsFinite(r.Width) && double.IsFinite(r.Height) && r.Width >= 0 && r.Height >= 0));
        Assert.Equal(180000d, layout.Sum(r => r.Width * r.Height), 5);
    }

    [Fact]
    public void NavigationUsesTheSnapshotAndKeepsZeroByteFilesAccessible()
    {
        var file = new FileItemViewModel(File(Root + @"\Family\empty.png", 0));
        var vm = new DiskMapViewModel();
        vm.Reload([file], Root, new ScanResult { FolderPath = Root, Files = [file.Model], IncludesSubfolders = true, UnreadableCount = 1 });
        Assert.Contains("parcial", vm.Coverage);
        vm.ActivateCommand.Execute(Assert.Single(vm.Nodes));
        Assert.True(vm.CanGoBack); Assert.True(vm.ShowList); Assert.False(vm.ShowMap);
        vm.ActivateCommand.Execute(Assert.Single(vm.Nodes));
        Assert.Same(file, vm.SelectedFile); Assert.False(file.CanApply);
        vm.GoBackCommand.Execute(null);
        Assert.Equal(Root, vm.CurrentPath); Assert.Null(vm.SelectedFile);
        Assert.False(vm.CanGoBack);
    }

    [Fact]
    public void RefreshAfterAFileLeavesTheInventoryClearsItsSelectionAndSize()
    {
        var file = new FileItemViewModel(File(Root + @"\sample.mp4", 500));
        var files = new List<FileItemViewModel> { file };
        var vm = new DiskMapViewModel();
        vm.Reload(files, Root, null); vm.ActivateCommand.Execute(Assert.Single(vm.Nodes));
        files.Clear(); vm.Reload(files, Root, null);
        Assert.False(vm.HasData); Assert.Null(vm.SelectedFile); Assert.Equal(0, vm.Current!.Bytes);
    }
}
