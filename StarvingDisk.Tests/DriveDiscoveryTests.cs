using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class DriveDiscoveryTests
{
    internal sealed class TestDrive(string root = "D:\\", DriveType type = DriveType.Fixed) : IStorageDrive
    {
        public string RootPath => root;
        public DriveType Type => type;
        public bool IsReady { get; set; } = true;
        public string Label => "Prueba";
        public long TotalBytes => ReadError is null ? Capacity : throw ReadError;
        public long FreeBytes => Free;
        public long AvailableBytes => Available;
        public long Capacity { get; set; } = 1000;
        public long Free { get; set; } = 400;
        public long Available { get; set; } = 300;
        public Exception? ReadError { get; set; }
    }

    [Fact]
    public async Task MeasurementsDistinguishTotalFreeSpaceFromUserQuota()
    {
        var service = new DriveDiscoveryService(() => [new TestDrive()]);
        var volume = Assert.Single(await service.DiscoverAsync());
        Assert.Equal(600, volume.UsedBytes);
        Assert.Equal(400, volume.FreeBytes);
        Assert.Equal(300, volume.AvailableBytes);
        Assert.Equal(60d, volume.UsedPercentage);
        Assert.True(volume.CanAnalyze);
    }

    [Fact]
    public async Task UnsupportedDrivesAreNotProbedForCapacity()
    {
        var service = new DriveDiscoveryService(() =>
            new[] { DriveType.Network, DriveType.CDRom, DriveType.Unknown, DriveType.NoRootDirectory, DriveType.Ram }
                .Select(type => new TestDrive(type: type) { ReadError = new InvalidOperationException("Must not be read") }));
        Assert.Empty(await service.DiscoverAsync());
    }

    [Fact]
    public async Task DisconnectedRemovableDriveHasNoInventedMetrics()
    {
        var drive = new TestDrive(type: DriveType.Removable) { IsReady = false,
            ReadError = new InvalidOperationException("Capacity must not be queried") };
        var volume = Assert.Single(await new DriveDiscoveryService(() => [drive]).DiscoverAsync());
        Assert.False(volume.CanAnalyze);
        Assert.Null(volume.TotalBytes);
        Assert.Null(volume.UsedBytes);
        Assert.Null(volume.AvailableBytes);
        Assert.NotNull(volume.UnavailableReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeviceFailureDoesNotHideOtherVolumes(bool denied)
    {
        var broken = new TestDrive("C:\\") { ReadError = denied
            ? new UnauthorizedAccessException() : new IOException("Disconnected during query") };
        var volumes = await new DriveDiscoveryService(() => [broken, new TestDrive()]).DiscoverAsync();
        Assert.Equal(2, volumes.Count);
        Assert.False(volumes[0].CanAnalyze);
        Assert.True(volumes[1].CanAnalyze);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(100, 101, 10)]
    [InlineData(100, -1, 0)]
    [InlineData(100, 50, -1)]
    [InlineData(100, 50, 51)]
    public async Task InconsistentMeasurementsAreUnavailable(long total, long free, long available)
    {
        var drive = new TestDrive { Capacity = total, Free = free, Available = available };
        var volume = Assert.Single(await new DriveDiscoveryService(() => [drive]).DiscoverAsync());
        Assert.False(volume.CanAnalyze);
        Assert.Null(volume.TotalBytes);
    }

    [Fact]
    public async Task FullDriveRemainsAnalyzable()
    {
        var volume = Assert.Single(await new DriveDiscoveryService(() =>
            [new TestDrive { Free = 0, Available = 0 }]).DiscoverAsync());
        Assert.True(volume.CanAnalyze);
        Assert.Equal(100d, volume.UsedPercentage);
    }

    [Fact]
    public async Task CancellationDoesNotReturnAnApparentlyCompleteList()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DriveDiscoveryService(() => [new TestDrive()]).DiscoverAsync(cancellation.Token));
    }

    [Fact]
    public async Task ProductionAdapterReadsActualLocalDriveMetadata()
    {
        var volumes = await new DriveDiscoveryService().DiscoverAsync();
        Assert.All(volumes, v =>
        {
            Assert.True(Path.IsPathFullyQualified(v.RootPath));
            Assert.True(v.Type is DriveType.Fixed or DriveType.Removable or DriveType.Unknown);
            if (v.CanAnalyze)
            {
                Assert.InRange(v.UsedPercentage, 0d, 100d);
                Assert.InRange(v.AvailableBytes!.Value, 0, v.FreeBytes!.Value);
            }
        });
    }
}

public sealed partial class SafetyTests
{
    private ScanViewModel CreateDriveScan(DriveDiscoveryService discovery) => new(
        new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
        new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(),
        new ProtectionService(), _store,
        new FilePreferenceStore(Path.Combine(_root, "preferences.json")),
        new ProjectStore(Path.Combine(_root, "projects.json")), discovery);

    [Fact]
    public async Task DriveCardScansNestedFilesAndAllowsExplicitActions()
    {
        var file = CreateFile("Carpeta/archivo sin extensión", "datos originales");
        var scan = CreateDriveScan(new DriveDiscoveryService(() => [new DriveDiscoveryTests.TestDrive(_root)]));
        await scan.RefreshDrivesAsync();
        await scan.AnalyzeDriveAsync(Assert.Single(scan.Volumes));
        Assert.True(scan.IncludeSubfolders);
        Assert.NotNull(scan.LastResult);
        Assert.Contains(scan.LastResult.Files, f => f.FullPath == file.FullPath);
        var item = new FileItemViewModel(Assert.Single(scan.LastResult.Files, f => f.FullPath == file.FullPath));
        Assert.True(item.CanSendToRecycleBin);
        Assert.False(item.IsSelected);
        Assert.Equal("datos originales", File.ReadAllText(file.FullPath));
    }

    [Fact]
    public async Task DisconnectionBeforeAnalyzeDoesNotScanPreviousFolder()
    {
        var drive = new DriveDiscoveryTests.TestDrive(_root);
        var scan = CreateDriveScan(new DriveDiscoveryService(() => [drive]));
        scan.SelectFolder(_root);
        await scan.RefreshDrivesAsync();
        var card = Assert.Single(scan.Volumes);
        drive.IsReady = false;
        await scan.AnalyzeDriveAsync(card);
        Assert.Null(scan.LastResult);
        Assert.False(scan.IsBusy);
        Assert.False(Assert.Single(scan.Volumes).CanAnalyze);
    }

    [Fact]
    public async Task RefreshFailureClearsOutdatedMeasurementsAndAllowsRetry()
    {
        var fail = false;
        var scan = CreateDriveScan(new DriveDiscoveryService(() => fail
            ? throw new IOException("discovery failed") : [new DriveDiscoveryTests.TestDrive(_root)]));
        await scan.RefreshDrivesAsync();
        Assert.Single(scan.Volumes);
        fail = true;
        await scan.RefreshDrivesAsync();
        Assert.Empty(scan.Volumes);
        Assert.False(scan.IsRefreshingDrives);
        Assert.Contains("No se pudieron", scan.DriveStatus);
        fail = false;
        await scan.RefreshDrivesAsync();
        Assert.Single(scan.Volumes);
    }

    [Fact]
    public async Task BusyWorkspaceRejectsDriveScanWithoutChangingScope()
    {
        var calls = 0;
        var scan = CreateDriveScan(new DriveDiscoveryService(() => { calls++; return []; }));
        scan.IsBusy = true;
        await scan.AnalyzeDriveAsync(new StorageVolumeViewModel(new StorageVolume(_root,
            DriveType.Fixed, "Prueba", 1000, 400, 300, null)));
        Assert.Equal(0, calls);
        Assert.False(scan.IncludeSubfolders);
        Assert.Null(scan.LastResult);
    }
}
