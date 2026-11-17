using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChoosingReferenceRestoresScopeWithoutScanningAndClearsOldInventory(bool sameFolder)
    {
        _store.Save(new AppSettings { ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false });
        var original = CreateFile("baseline-choice.txt", "original content");
        var target = sameFolder ? _root : Path.Combine(_root, "other-folder");
        Directory.CreateDirectory(target);
        var context = BatchContext(); var preferences = PreferenceStore();
        var projects = new ProjectStore(Path.Combine(_root, "choice-projects.json"));
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root);
        var main = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan,
            context.View, new ImpactPreviewService(), new DocumentOrganizerService(), context.History, context.Actions, preferences, projects,
            new ProjectPlanService(context.Actions, projects, Path.Combine(_root, "choice-plans")));
        var listener = new object(); var started = 0;
        try
        {
            await scan.ScanAsync(); await main.ChangesVM.PendingLoad;
            Assert.True(main.HasScanResults); Assert.NotNull(scan.LastResult);
            var originalBytes = File.ReadAllBytes(original.FullPath);
            var store = new ScanBaselineStore(Path.Combine(_root, "choice-references"));
            await store.ObserveAsync(new ScanResult { FolderPath = target, IncludesSubfolders = true, RootIdentity = new(1, 5, 0), Files = [] });
            var metadata = Directory.GetFiles(Path.Combine(_root, "choice-references")).ToDictionary(path => path, File.ReadAllBytes);
            using var manager = new BaselineManagerViewModel(store); await manager.RefreshAsync();
            manager.FolderSelectionRequested += main.ChooseBaselineFolder;
            WeakReferenceMessenger.Default.Register<ScanStartedMessage>(listener, (_, _) => started++);
            main.ActiveSection = "Map"; scan.WatchEnabled = true;
            manager.ChooseFolderCommand.Execute(null);
            Assert.Equal(target, scan.FolderPath); Assert.True(scan.IncludeSubfolders);
            Assert.False(scan.IsBusy); Assert.False(scan.WatchEnabled); Assert.Null(scan.LastResult);
            Assert.False(main.HasScanResults); Assert.Empty(main.Files); Assert.Equal("Overview", main.ActiveSection);
            Assert.Equal(0, started); Assert.Contains("Pulsa Analizar", main.StatusText);
            Assert.Equal(originalBytes, File.ReadAllBytes(original.FullPath));
            foreach (var file in metadata) Assert.Equal(file.Value, File.ReadAllBytes(file.Key));
            var missing = manager.Selected! with { FolderPath = Path.Combine(target, "missing") };
            Assert.False(main.ChooseBaselineFolder(missing)); Assert.Equal(target, scan.FolderPath);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(listener); WeakReferenceMessenger.Default.UnregisterAll(main);
            main.MapVM.Dispose(); main.ChangesVM.Dispose(); scan.DisposeActivityMonitor();
            await main.ChangesVM.PendingLoad;
        }
    }
}
