using System.Diagnostics;
using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class BaselineCatalogTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "StarvingDisk-CatalogTests");
    private readonly string _directory;
    private DateTime _clock = DateTime.UtcNow.AddMinutes(-1);
    public BaselineCatalogTests() { _directory = Path.Combine(_base, Guid.NewGuid().ToString("N")); }
    private ScanBaselineStore Store() => new(_directory);
    private ScanResult Scan(string root = @"Z:\Offline folder", bool recursive = false)
    {
        _clock = _clock.AddSeconds(1);
        return new() { FolderPath = root, Files = [], RootIdentity = new(1, 5, 0), CompletedUtc = _clock, IncludesSubfolders = recursive };
    }
    [Fact]
    public async Task ListsScopesAndMetadataWithoutAccessingTheReferencedFolder()
    {
        var store = Store();
        Assert.Empty((await store.ListAsync()).References);
        await store.ObserveAsync(Scan()); await store.ObserveAsync(Scan());
        await store.ObserveAsync(Scan(recursive: true));
        var catalog = await store.ListAsync();
        Assert.Equal(2, catalog.References.Count); Assert.False(catalog.Truncated);
        Assert.All(catalog.References, entry => { Assert.Equal(@"Z:\Offline folder", entry.FolderPath); Assert.True(entry.CanForget); });
        Assert.Equal(Directory.GetFiles(_directory, "*.json*").Sum(path => new FileInfo(path).Length), catalog.References.Sum(entry => entry.MetadataBytes));
        await store.ForgetReferenceAsync(catalog.References.Single(entry => entry.Recursive == false));
        Assert.True(Assert.Single((await store.ListAsync()).References).Recursive);
        Assert.Empty(Directory.GetFiles(_directory, "*.bak"));
    }
    [Fact]
    public async Task UpdatedReferenceCannotBeForgottenUsingAnOlderCatalogEntry()
    {
        var store = Store(); await store.ObserveAsync(Scan());
        var entry = Assert.Single((await store.ListAsync()).References);
        await store.ObserveAsync(Scan());
        await Assert.ThrowsAsync<IOException>(() => store.ForgetReferenceAsync(entry));
        Assert.Single(Directory.GetFiles(_directory, "*.json"));
        Assert.Single(Directory.GetFiles(_directory, "*.bak"));
    }
    [Fact]
    public async Task ExplicitForgetHandlesDamagedRecordsAndOrphanBackupsButPreservesUnknownFiles()
    {
        var store = Store(); await store.ObserveAsync(Scan());
        var path = Directory.GetFiles(_directory, "*.json").Single(); File.WriteAllText(path, "{broken");
        var damaged = Assert.Single((await store.ListAsync()).References);
        Assert.Null(damaged.FolderPath); Assert.True(damaged.CanForget);
        await store.ForgetReferenceAsync(damaged);
        await store.ObserveAsync(Scan());
        path = Directory.GetFiles(_directory, "*.json").Single(); File.Move(path, path + ".bak");
        File.WriteAllText(Path.Combine(_directory, "not-owned.json"), "retain");
        var catalog = await store.ListAsync(); var orphan = Assert.Single(catalog.References);
        Assert.Equal(1, catalog.Unrecognized); Assert.Contains("Solo respaldo", orphan.Status);
        await store.ForgetReferenceAsync(orphan);
        Assert.Equal("retain", File.ReadAllText(Path.Combine(_directory, "not-owned.json")));
    }
    [Fact]
    public async Task OversizedOrLinkedBackupDoesNotPermitDeletion()
    {
        var store = Store(); await store.ObserveAsync(Scan());
        var path = Directory.GetFiles(_directory, "*.json").Single();
        using (var file = new FileStream(path + ".bak", FileMode.CreateNew, FileAccess.Write)) file.SetLength(16 * 1024 * 1024 + 1);
        Assert.False(Assert.Single((await store.ListAsync()).References).CanForget);
        File.Delete(path + ".bak");
        var outside = Path.Combine(_directory, "outside"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "keep.txt"), "retain");
        using var command = Process.Start(new ProcessStartInfo("cmd.exe") { Arguments = $"/c mklink /J \"{path}.bak\" \"{outside}\"", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        command.WaitForExit(); Assert.Equal(0, command.ExitCode);
        try
        {
            var entry = Assert.Single((await store.ListAsync()).References); Assert.False(entry.CanForget);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ForgetReferenceAsync(entry));
            Assert.Equal("retain", File.ReadAllText(Path.Combine(outside, "keep.txt"))); Assert.True(File.Exists(path));
        }
        finally { Directory.Delete(path + ".bak"); }
    }
    [Fact]
    public async Task ManagerForgettingCurrentScopeInvalidatesChangesWithoutStartingAnotherScan()
    {
        var store = Store(); var first = Scan(); await store.ObserveAsync(first);
        using var changes = new ScanChangesViewModel(store); changes.Observe(Scan()); await changes.PendingLoad;
        Assert.True(changes.Report.Compared);
        using var manager = changes.CreateReferenceManager(); manager.ReferenceForgotten += entry => changes.ReferenceForgotten(entry.Key);
        await manager.RefreshAsync();
        Assert.True(manager.ForgetSelectedCommand.CanExecute(null));
        await manager.ForgetSelectedCommand.ExecuteAsync(null);
        Assert.Empty(manager.References); Assert.False(changes.Report.Compared); Assert.False(changes.IsBusy);
        Assert.Contains("olvidada", changes.Report.Status);
    }
    [Fact]
    public async Task CompletedForgetStillNotifiesHostWhenTheManagerWasClosedDuringCommit()
    {
        var entry = new BaselineReference(new string('A', 64), @"C:\Observed", false, DateTime.UtcNow, 0, 1, "") { Stamp = "reviewed" };
        var store = new DelayedCatalog(entry);
        var manager = new BaselineManagerViewModel(store);
        await manager.RefreshAsync();
        var notifications = 0; manager.ReferenceForgotten += _ => notifications++;
        var committing = manager.ForgetSelectedCommand.ExecuteAsync(null);
        Assert.True(manager.IsBusy);
        manager.Dispose(); store.Commit.SetResult(); await committing;
        Assert.Equal(1, notifications);
        Assert.Single(manager.References); // The closed view is not refreshed, but its host has been notified.
    }
    private sealed class DelayedCatalog(BaselineReference entry) : IBaselineCatalogStore
    {
        internal TaskCompletionSource Commit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<BaselineCatalog> ListAsync(CancellationToken token = default) => Task.FromResult(new BaselineCatalog([entry], false, 0));
        public Task ForgetReferenceAsync(BaselineReference value, CancellationToken token = default) => Commit.Task; // Models an already committed native call.
    }
    [Fact]
    public async Task FolderChoiceUsesOnlyTheReviewedRowAndStopsAfterDispose()
    {
        var store = Store(); await store.ObserveAsync(Scan(_directory));
        using var manager = new BaselineManagerViewModel(store); await manager.RefreshAsync();
        var entry = manager.Selected!; var requests = 0; var chosen = 0;
        manager.FolderSelectionRequested += value => { Assert.Same(entry, value); requests++; return true; };
        manager.FolderChosen += () => chosen++;
        manager.Selected = null;
        manager.Selected = entry with { }; // Record equality is not evidence that this row was listed.
        Assert.False(manager.ChooseFolderCommand.CanExecute(null)); manager.ChooseFolderCommand.Execute(null);
        manager.Selected = null;
        manager.Selected = entry;
        Assert.True(manager.ChooseFolderCommand.CanExecute(null)); manager.ChooseFolderCommand.Execute(null);
        Assert.Equal(1, requests); Assert.Equal(1, chosen);
        Assert.Single((await store.ListAsync()).References);
        manager.Dispose(); manager.ChooseFolderCommand.Execute(null);
        Assert.False(manager.ChooseFolderCommand.CanExecute(null)); Assert.Equal(1, requests);
    }
    [Fact]
    public async Task UnavailableFolderDoesNotRequestNavigationOrRemoveItsReference()
    {
        var store = Store(); await store.ObserveAsync(Scan(Path.Combine(_directory, "missing")));
        using var manager = new BaselineManagerViewModel(store); await manager.RefreshAsync();
        var requests = 0; manager.FolderSelectionRequested += _ => { requests++; return true; };
        manager.FolderChosen += () => throw new InvalidOperationException("Unavailable folder must stay open.");
        manager.ChooseFolderCommand.Execute(null);
        Assert.Equal(0, requests); Assert.Contains("no está disponible", manager.Status);
        Assert.Single(manager.References); Assert.Single((await store.ListAsync()).References);
    }
    [Fact]
    public async Task HostRejectionDoesNotCloseTheManager()
    {
        var store = Store(); await store.ObserveAsync(Scan(_directory));
        using var manager = new BaselineManagerViewModel(store); await manager.RefreshAsync();
        manager.FolderSelectionRequested += _ => false;
        manager.FolderChosen += () => throw new InvalidOperationException("Rejected folder must stay open.");
        manager.ChooseFolderCommand.Execute(null);
        Assert.Contains("No se pudo elegir", manager.Status); Assert.Single(manager.References);
    }
    [Fact]
    public async Task BusyOrIncompleteReferencesCannotChooseFolders()
    {
        Directory.CreateDirectory(_directory);
        var entry = new BaselineReference(new string('B', 64), _directory, true, DateTime.UtcNow, 0, 1, "") { Stamp = "reviewed" };
        var store = new DelayedCatalog(entry);
        using var manager = new BaselineManagerViewModel(store); await manager.RefreshAsync();
        foreach (var incomplete in new[] { entry with { Recursive = null }, entry with { Stamp = null }, entry with { FolderPath = null } })
        {
            manager.References.Add(incomplete); manager.Selected = incomplete;
            Assert.False(manager.ChooseFolderCommand.CanExecute(null));
        }
        manager.Selected = entry;
        var committing = manager.ForgetSelectedCommand.ExecuteAsync(null);
        Assert.True(manager.IsBusy); Assert.False(manager.ChooseFolderCommand.CanExecute(null));
        store.Commit.SetResult(); await committing;
    }
    [Fact]
    public async Task CancellationAndUnreviewedParametersCannotRemoveMetadata()
    {
        var store = Store(); await store.ObserveAsync(Scan());
        var entry = Assert.Single((await store.ListAsync()).References);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ForgetReferenceAsync(entry, canceled.Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ForgetReferenceAsync(new("..\\outside", null, null, null, null, 0, "")));
        Assert.Single(Directory.GetFiles(_directory, "*.json"));
    }
    public void Dispose()
    {
        if (Path.GetDirectoryName(Path.GetFullPath(_directory)) != Path.GetFullPath(_base) || !Guid.TryParseExact(Path.GetFileName(_directory), "N", out _)) throw new IOException("Fixture fuera de su raíz.");
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
