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
    public async Task FinishedOrCancelledScanClearsWorkingTitleAndAllowsRetry(bool cancel)
    {
        _store.Save(new AppSettings { ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false });
        CreateFile("scan-presentation.txt", "read-only fixture");
        var context = BatchContext(); var preferences = PreferenceStore();
        var projects = new ProjectStore(Path.Combine(_root, "presentation-projects.json"));
        var impact = new ImpactPreviewService(); var organizer = new DocumentOrganizerService();
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root);
        var main = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan,
            context.View, impact, organizer, context.History, context.Actions, preferences, projects,
            new ProjectPlanService(context.Actions, projects, Path.Combine(_root, "presentation-plans")));
        var listener = new object();
        WeakReferenceMessenger.Default.Register<ScanStartedMessage>(listener, (_, message) =>
        {
            if (cancel && message.FolderPath == _root) scan.StopScanCommand.Execute(null);
        });
        try
        {
            await scan.ScanAsync();
            await main.ChangesVM.PendingLoad;
            Assert.False(scan.IsBusy); Assert.True(scan.ScanCommand.CanExecute(null));
            Assert.Equal(string.Empty, scan.BusyText);
            Assert.DoesNotContain("trabajando", main.WindowTitleText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Analizando", main.HeroHeadline, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(!cancel, main.HasScanResults);
            if (cancel) Assert.Contains("detenido", main.HeroHeadline);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(listener); WeakReferenceMessenger.Default.UnregisterAll(main);
            main.MapVM.Dispose(); main.ChangesVM.Dispose(); scan.DisposeActivityMonitor();
            await main.ChangesVM.PendingLoad;
        }
    }
}
