using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private sealed class FixtureWindowsFolders(string? path) : IWindowsFolderResolver
    {
        public WindowsFolder? LastRequested { get; private set; }
        public string? Resolve(WindowsFolder folder) { LastRequested = folder; return path is null ? null : Path.Combine(path, folder.ToString()); }
    }

    [Theory]
    [InlineData(WindowsFolder.Desktop)]
    [InlineData(WindowsFolder.Downloads)]
    [InlineData(WindowsFolder.Documents)]
    [InlineData(WindowsFolder.Pictures)]
    [InlineData(WindowsFolder.Music)]
    [InlineData(WindowsFolder.Videos)]
    public async Task SixWindowsShortcutsAnalyzeOnlyTheirResolvedFolderAndKeepScope(WindowsFolder folder)
    {
        await ExerciseShortcut(folder, missing: false, busy: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsShortcutCannotScanThePreviousFolderWhenUnavailableOrBusy(bool busy)
    {
        await ExerciseShortcut(WindowsFolder.Pictures, missing: !busy, busy);
    }

    private async Task ExerciseShortcut(WindowsFolder folder, bool missing, bool busy)
    {
        _store.Save(new AppSettings { ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false, Rules = [] });
        var zones = Path.Combine(_root, "Redirected locations");
        var expected = Path.Combine(zones, folder.ToString());
        if (!missing) CreateFile(Path.Combine("Redirected locations", folder.ToString(), "keep.txt"), "unchanged");
        var preferences = PreferenceStore(); var projects = new ProjectStore(Path.Combine(_root, "shortcut-projects.json"));
        var context = BatchContext();
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root); scan.IncludeSubfolders = true;
        var resolver = new FixtureWindowsFolders(zones);
        var main = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan, context.View,
            new ImpactPreviewService(), new DocumentOrganizerService(), context.History, context.Actions, preferences, projects,
            windowsFolders: resolver);
        var listener = new object(); var started = new List<string>();
        WeakReferenceMessenger.Default.Register<ScanStartedMessage>(listener, (_, message) => started.Add(message.FolderPath));
        try
        {
            scan.IsBusy = busy;
            Assert.Equal(!busy, main.SelectWindowsFolderAndScanCommand.CanExecute(folder));
            await main.SelectWindowsFolderAndScanCommand.ExecuteAsync(folder);
            await main.ChangesVM.PendingLoad;
            Assert.True(scan.IncludeSubfolders);
            if (missing || busy)
            {
                Assert.Empty(started); Assert.Equal(_root, scan.FolderPath); Assert.Null(scan.LastResult);
                if (missing) Assert.Contains("no está disponible", main.StatusText);
            }
            else
            {
                Assert.Equal(new[] { expected }, started); Assert.Equal(expected, scan.FolderPath);
                Assert.Equal(folder, main.CurrentWindowsFolder); Assert.True(scan.LastResult!.IncludesSubfolders);
                Assert.Single(scan.LastResult.Files); Assert.Equal("unchanged", File.ReadAllText(Path.Combine(expected, "keep.txt")));
            }
            Assert.False(main.SelectWindowsFolderAndScanCommand.CanExecute((WindowsFolder)999));
            var count = started.Count;
            await main.SelectWindowsFolderAndScanCommand.ExecuteAsync((WindowsFolder)999);
            Assert.Equal(count, started.Count);
            scan.IsBusy = false;
            context.View.IsExecuting = true;
            Assert.False(main.SelectWindowsFolderAndScanCommand.CanExecute(folder));
            await main.SelectWindowsFolderAndScanCommand.ExecuteAsync(folder);
            Assert.Equal(count, started.Count);
        }
        finally
        {
            context.View.IsExecuting = false; scan.IsBusy = false;
            WeakReferenceMessenger.Default.UnregisterAll(listener); WeakReferenceMessenger.Default.UnregisterAll(main);
            main.MapVM.Dispose(); main.ChangesVM.Dispose(); scan.DisposeActivityMonitor(); await main.ChangesVM.PendingLoad;
        }
    }
}
