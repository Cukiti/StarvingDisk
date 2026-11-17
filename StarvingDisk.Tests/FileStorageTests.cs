using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newName, string existingName, IntPtr security);

    private string AddHardLink(FileItem original, string relativePath)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!CreateHardLinkW(@"\\?\" + path, @"\\?\" + original.FullPath, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return path;
    }

    private string StorageRoot => Path.Combine(_root, "Datos");
    private Task<ScanResult> StorageInventory(IFileStorageInfoReader? reader = null)
    {
        Directory.CreateDirectory(StorageRoot);
        return new FileScanService(reader ?? new FileStorageInfoReader()).ScanAsync(StorageRoot,
            scanOptions: new ScanOptions { IncludeSubfolders = true });
    }

    [Fact]
    public async Task RealHardLinksShareIdentityAndAreCountedOnlyOnce()
    {
        var original = CreateFile("Datos/Original/sin extensión ñ", "contenido compartido");
        var alias = AddHardLink(original, "Datos/Otra carpeta/enlace ñ.txt");
        var result = await StorageInventory();
        var files = result.Files.Where(f => f.FullPath == original.FullPath || f.FullPath == alias).ToArray();
        Assert.Equal(2, files.Length);
        Assert.NotNull(files[0].StorageInfo?.Identity);
        Assert.Equal(files[0].StorageInfo!.Identity, files[1].StorageInfo!.Identity);
        Assert.All(files, f => Assert.Equal(2u, f.StorageInfo!.LinkCount));
        Assert.Equal(original.SizeBytes, result.StorageSummary!.DistinctLogicalBytes);
        Assert.Equal(1, result.StorageSummary.SharedPathCount);
        Assert.Equal(files[0].StorageInfo!.AllocatedBytes, result.StorageSummary.AllocatedBytes);
        var tree = DiskMapService.Build(StorageRoot, result.Files);
        Assert.Equal(original.SizeBytes, tree.Bytes);
        Assert.Equal(2, tree.FileCount);
        Assert.Equal(2, tree.Children.Sum(n => n.FileCount));
        var aliasLeaf = tree.Children.SelectMany(n => n.Children).Single(n => n.Bytes == 0);
        Assert.NotNull(aliasLeaf.File);
    }

    [Fact]
    public async Task IdenticalCopiesHaveDistinctIdentityAndBothConsumeAllocation()
    {
        var original = CreateFile("Datos/original.txt", "mismo contenido");
        CreateFile("Datos/copia.txt", "mismo contenido");
        var result = await StorageInventory();
        Assert.Equal(2, result.Files.Select(f => f.StorageInfo!.Identity).Distinct().Count());
        Assert.Equal(0, result.StorageSummary!.SharedPathCount);
        Assert.Equal(original.SizeBytes * 2, result.StorageSummary.DistinctLogicalBytes);
        Assert.Equal(result.Files.Sum(f => f.StorageInfo!.AllocatedBytes!.Value), result.StorageSummary.AllocatedBytes);
    }

    [Fact]
    public async Task HardLinksAreProtectedAndNeverMarkedAsIndependentDuplicates()
    {
        var original = CreateFile("Datos/original.txt");
        AddHardLink(original, "Datos/enlace.txt");
        var files = (await new FileScanService().ScanAsync(StorageRoot)).Files.ToList();
        await new DuplicateDetectionService().DetectAsync(files);
        Assert.All(files, f => Assert.Null(f.DuplicateGroupId));
        _protection.Apply(files, _store.LoadForAction());
        Assert.All(files, f => Assert.True(f.IsProtected));
        Assert.All(files, f => Assert.Contains("Enlace físico", f.ProtectionReason));
    }

    [Fact]
    public void HardLinkCreatedAfterSnapshotBlocksDirectMoveAndTrash()
    {
        var original = CreateFile("original.txt");
        var alias = AddHardLink(original, "enlace.txt");
        var service = new FileActionService(_store);
        Assert.Throws<InvalidOperationException>(() => service.MoveFile(original.FullPath, Path.Combine(_root, "Destino")));
        Assert.Throws<InvalidOperationException>(() => service.TrashFile(alias));
        Assert.True(File.Exists(original.FullPath));
        Assert.True(File.Exists(alias));
        Assert.Equal(0, service.UndoCount);
    }

    [Fact]
    public async Task ReplacingFileWithSameContentAndDatesIsRejectedByIdentity()
    {
        var original = CreateFile("Datos/original.txt", "mismo contenido");
        var scanned = Assert.Single((await new FileScanService().ScanAsync(StorageRoot)).Files);
        Assert.NotNull(scanned.StorageInfo!.Identity);
        File.Move(original.FullPath, Path.Combine(_root, "anterior.txt"));
        File.WriteAllText(original.FullPath, "mismo contenido");
        File.SetCreationTimeUtc(original.FullPath, scanned.CreatedUtc);
        File.SetLastWriteTimeUtc(original.FullPath, scanned.ModifiedUtc);
        var exception = Assert.Throws<InvalidOperationException>(() => new FileActionService(_store)
            .MoveToFolder(scanned, Path.Combine(_root, "Destino")));
        Assert.Contains("identidad", exception.Message);
        Assert.True(File.Exists(original.FullPath));
    }

    [Fact]
    public async Task MissingIdentityRetainsFileButNeverInventsUniqueOrAllocatedTotal()
    {
        CreateFile("Datos/archivo.txt");
        var result = await StorageInventory(new UnknownStorageReader());
        Assert.Single(result.Files);
        Assert.Null(result.StorageSummary!.DistinctLogicalBytes);
        Assert.Null(result.StorageSummary.AllocatedBytes);
        Assert.Equal(1, result.StorageSummary.IdentityUnavailableCount);
        var scan = CreateDriveScan(new DriveDiscoveryService(() => []));
        scan.LastResult = result;
        Assert.Contains("no hay total", scan.StorageMeasurementText);
        Assert.Contains("no disponible", new FileItemViewModel(result.Files[0]).StorageDetailsText);
    }

    private sealed class UnknownStorageReader : IFileStorageInfoReader
    {
        public FileStorageInfo Read(string path, long expectedLength) => new(null, null, null, "Identidad no disponible en prueba.");
    }

    [Fact]
    public void LongUnicodePathsHaveRealMetadataWithoutContentReads()
    {
        var relative = string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("carpeta de pruebas áéñ", 12)) + "\\sin extensión";
        var file = CreateFile(relative, "texto");
        Assert.True(file.FullPath.Length > 260);
        var storage = new FileStorageInfoReader().Read(file.FullPath, file.SizeBytes);
        Assert.NotNull(storage.Identity);
        Assert.NotNull(storage.AllocatedBytes);
        Assert.Null(storage.Issue);
        Assert.Equal("texto", File.ReadAllText(file.FullPath));
    }

    [Fact]
    public async Task EmptyInventoryHasZeroMeasuredTotals()
    {
        var result = await StorageInventory();
        Assert.Equal(0, result.StorageSummary!.DistinctLogicalBytes);
        Assert.Equal(0, result.StorageSummary.AllocatedBytes);
    }

    [Fact]
    public void MissingAndChangedFilesReturnUnknownMetadata()
    {
        var reader = new FileStorageInfoReader();
        var missing = reader.Read(Path.Combine(_root, "no-existe.txt"), 0);
        Assert.Null(missing.Identity);
        Assert.Null(missing.AllocatedBytes);
        var file = CreateFile("cambio.txt");
        var changed = reader.Read(file.FullPath, file.SizeBytes + 1);
        Assert.Null(changed.Identity);
        Assert.NotNull(changed.Issue);
    }
}

public sealed class StorageSummaryTests
{
    private static FileItem File(string path, FileIdentity identity, long? allocated) => new()
    {
        FullPath = path, Name = "archivo", Extension = "", SizeBytes = 100,
        StorageInfo = new(identity, allocated, 1, null)
    };

    [Fact]
    public void FileIdAloneDoesNotMergeDifferentVolumes()
    {
        var summary = StorageSummary.FromFiles([
            File(@"C:\a", new(1, 2, 3), 4096), File(@"D:\a", new(2, 2, 3), 4096)]);
        Assert.Equal(200, summary.DistinctLogicalBytes);
        Assert.Equal(8192, summary.AllocatedBytes);
        Assert.Equal(0, summary.SharedPathCount);
    }

    [Fact]
    public void MissingAllocationDoesNotMasqueradeAsZero()
    {
        var summary = StorageSummary.FromFiles([File(@"C:\a", new(1, 2, 3), null)]);
        Assert.Equal(100, summary.DistinctLogicalBytes);
        Assert.Null(summary.AllocatedBytes);
        Assert.Equal(1, summary.AllocationUnavailableCount);
    }

    [Fact]
    public void MapSubsetCountsSharedFileWhenOriginalPathIsAbsent()
    {
        var file = File(@"C:\Inventory\alias", new(1, 2, 3), 4096);
        var tree = DiskMapService.Build(@"C:\Inventory", [file]);
        Assert.Equal(100, tree.Bytes);
        Assert.Equal(1, tree.FileCount);
    }
}
