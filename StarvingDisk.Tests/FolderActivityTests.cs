using System.IO;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using StarvingDisk.Models;
using CommunityToolkit.Mvvm.Messaging;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public async Task NativeWatcherObservesCreateRenameDeleteWithoutChangingContents()
    {
        using var monitor = new FolderActivityMonitor();
        monitor.Start(_root, false);
        var path = Path.Combine(_root, "activity.txt");
        File.WriteAllText(path, "original");
        await WaitForActivity(monitor);
        monitor.Acknowledge(monitor.Checkpoint());
        var renamed = Path.Combine(_root, "renamed.txt");
        File.Move(path, renamed);
        await WaitForActivity(monitor);
        Assert.Equal("original", File.ReadAllText(renamed));
        monitor.Acknowledge(monitor.Checkpoint());
        File.Delete(renamed);
        await WaitForActivity(monitor);
        Assert.Empty(Directory.GetFiles(_root, "*.txt"));
    }

    [Fact]
    public async Task NativeWatcherRespectsSelectedDepth()
    {
        var file = CreateFile("nested/child.txt");
        using var monitor = new FolderActivityMonitor();
        monitor.Start(_root, false);
        File.AppendAllText(file.FullPath, "first level excluded");
        await Task.Delay(350);
        Assert.False(monitor.State.HasActivity);
        File.WriteAllText(Path.Combine(_root, "positive-control.txt"), "root");
        await WaitForActivity(monitor);
        monitor.Start(_root, true);
        File.AppendAllText(file.FullPath, "recursive included");
        await WaitForActivity(monitor);
    }

    [Fact]
    public void CompletedScanAcknowledgesOnlyActivityBeforeItsStart()
    {
        using var monitor = new FolderActivityMonitor(); monitor.Start(_root, false);
        var session = monitor.Checkpoint().Session;
        monitor.Signal(session, false);
        var checkpoint = monitor.Checkpoint();
        monitor.Signal(session, false); // Event during the inventory must survive completion.
        monitor.Acknowledge(checkpoint);
        Assert.True(monitor.State.HasActivity);
        monitor.Acknowledge(monitor.Checkpoint());
        Assert.False(monitor.State.HasActivity);
    }

    [Fact]
    public void OldSessionEventsAndAcknowledgementsCannotAffectNewScope()
    {
        using var monitor = new FolderActivityMonitor(); monitor.Start(_root, false);
        var old = monitor.Checkpoint(); monitor.Signal(old.Session, false);
        old = monitor.Checkpoint();
        monitor.Start(_root, true);
        var current = monitor.Checkpoint();
        monitor.Signal(old.Session, true);
        Assert.False(monitor.State.Failed); Assert.False(monitor.State.HasActivity);
        monitor.Signal(current.Session, false); monitor.Acknowledge(old);
        Assert.True(monitor.State.HasActivity);
        monitor.Stop(); monitor.Signal(current.Session, true);
        Assert.Equal(default, monitor.State);
    }

    [Fact]
    public void WatcherFailureStaysUncertainAfterSuccessfulScanUntilExplicitRestart()
    {
        using var monitor = new FolderActivityMonitor(); monitor.Start(_root, false);
        monitor.Signal(monitor.Checkpoint().Session, true);
        monitor.Acknowledge(monitor.Checkpoint());
        Assert.True(monitor.State.Failed); Assert.False(monitor.State.Running);
        monitor.Start(_root, false);
        Assert.True(monitor.State.Running); Assert.False(monitor.State.Failed);
    }

    [Fact]
    public void WatcherRejectsUnsafeUnavailableAndWholeVolumeTargetsAndReleasesOnDispose()
    {
        using var monitor = new FolderActivityMonitor();
        Assert.Throws<IOException>(() => monitor.Start(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), false));
        Assert.Throws<IOException>(() => monitor.Start(Path.GetPathRoot(_root)!, true));
        Assert.Throws<ArgumentException>(() => monitor.Start(Path.Combine(_root, "missing"), false));
        monitor.Start(_root, false); monitor.Dispose();
        Assert.False(monitor.State.Running);
        Assert.Throws<ObjectDisposedException>(() => monitor.Start(_root, false));
    }

    [Fact]
    public void ActivityOptInIsNotPersistedAndChangingFolderOrDepthStopsIt()
    {
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store);
        try
        {
            scan.SelectFolder(_root); Assert.False(scan.WatchEnabled);
            scan.WatchEnabled = true; Assert.Contains("primer nivel", scan.ActivityStatus);
            scan.IncludeSubfolders = true; Assert.False(scan.WatchEnabled);
            scan.WatchEnabled = true; Assert.Contains("con subcarpetas", scan.ActivityStatus);
            var nested = Path.Combine(_root, "another"); Directory.CreateDirectory(nested);
            scan.SelectFolder(nested); Assert.False(scan.WatchEnabled);
            scan.WatchEnabled = true; scan.DisposeActivityMonitor();
            scan.WatchEnabled = true; Assert.False(scan.WatchEnabled);
        }
        finally { scan.DisposeActivityMonitor(); }
    }

    private static async Task WaitForActivity(FolderActivityMonitor monitor)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!monitor.State.HasActivity && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(monitor.State.HasActivity); Assert.False(monitor.State.Failed);
    }

    private ScanViewModel ActivityScanModel(FolderActivityMonitor? monitor = null)
    {
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store,
            activityMonitor: monitor);
        scan.SelectFolder(_root);
        return scan;
    }

    [Fact]
    public async Task ActivityReviewPreservesIncompleteStateAndGuardsTheManualCommandWhileBusy()
    {
        var scan = ActivityScanModel();
        try
        {
            Assert.False(scan.RefreshActivityCommand.CanExecute(null));
            scan.WatchEnabled = true;
            Assert.Equal(FolderActivityReviewState.Watching, scan.ActivityReviewState);
            Assert.False(scan.ActivityNeedsReview);
            var checkpoint = scan.BeginActivityScan();
            Assert.Equal(FolderActivityReviewState.Scanning, scan.ActivityReviewState);
            scan.CompleteActivityScan(checkpoint, false);
            Assert.Equal(FolderActivityReviewState.Incomplete, scan.ActivityReviewState);
            Assert.True(scan.RefreshActivityCommand.CanExecute(null));
            scan.IsBusy = true;
            Assert.False(scan.RefreshActivityCommand.CanExecute(null));
            await scan.RefreshActivityCommand.ExecuteAsync(null);
            Assert.Null(scan.LastResult);
            scan.IsBusy = false;
            Assert.True(scan.RefreshActivityCommand.CanExecute(null));
            scan.CompleteActivityScan(scan.BeginActivityScan(), true);
            Assert.Equal(FolderActivityReviewState.Watching, scan.ActivityReviewState);
            Assert.False(scan.RefreshActivityCommand.CanExecute(null));
        }
        finally { scan.DisposeActivityMonitor(); }
    }

    [Fact]
    public void PreviousScopeCompletionDoesNotMarkTheNewWatchSessionIncomplete()
    {
        var scan = ActivityScanModel();
        try
        {
            scan.WatchEnabled = true;
            var checkpoint = scan.BeginActivityScan();
            scan.IncludeSubfolders = true; scan.WatchEnabled = true;
            scan.CompleteActivityScan(checkpoint, false);
            Assert.Equal(FolderActivityReviewState.Watching, scan.ActivityReviewState);
            Assert.False(scan.ActivityNeedsReview);
            scan.DisposeActivityMonitor();
            Assert.Equal(FolderActivityReviewState.Off, scan.ActivityReviewState);
            Assert.False(scan.RefreshActivityCommand.CanExecute(null));
        }
        finally { scan.DisposeActivityMonitor(); }
    }

    [Fact]
    public async Task ExplicitActivityRefreshRunsRealReadOnlyScanAndPartialResultsRemainReviewable()
    {
        _store.Save(new AppSettings { Rules = [], ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false });
        var scan = ActivityScanModel();
        var path = CreateFile("original.txt", "must remain intact").FullPath;
        File.WriteAllText(Path.Combine(_root, "desktop.ini"), "fixed exclusion");
        try
        {
            scan.WatchEnabled = true;
            // A previous incomplete attempt enables the same manual retry path as an activity notice.
            scan.CompleteActivityScan(scan.BeginActivityScan(), false);
            await scan.RefreshActivityCommand.ExecuteAsync(null);
            Assert.True(scan.LastResult!.IsPartial);
            Assert.Equal(FolderActivityReviewState.Incomplete, scan.ActivityReviewState);
            Assert.Contains("parcial", scan.ActivityStatus);
            Assert.True(scan.ActivityNeedsReview); Assert.True(scan.RefreshActivityCommand.CanExecute(null));
            Assert.Equal("must remain intact", File.ReadAllText(path));
        }
        finally { scan.DisposeActivityMonitor(); }
    }

    [Fact]
    public async Task CancelledManualRefreshReleasesBusyStateAndKeepsRetryAvailable()
    {
        var scan = ActivityScanModel();
        var listener = new object();
        WeakReferenceMessenger.Default.Register<ScanStartedMessage>(listener, (_, message) =>
        {
            if (message.FolderPath == _root) scan.StopScanCommand.Execute(null);
        });
        try
        {
            scan.WatchEnabled = true;
            scan.CompleteActivityScan(scan.BeginActivityScan(), false);
            await scan.RefreshActivityCommand.ExecuteAsync(null);
            Assert.Null(scan.LastResult); Assert.False(scan.IsBusy);
            Assert.Equal(FolderActivityReviewState.Incomplete, scan.ActivityReviewState);
            Assert.True(scan.RefreshActivityCommand.CanExecute(null));
        }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); scan.DisposeActivityMonitor(); }
    }

    [Fact]
    public void ReactivationPreservesTheUnobservedIntervalUntilANewCompleteScan()
    {
        var monitor = new FolderActivityMonitor(); var scan = ActivityScanModel(monitor);
        try
        {
            Assert.False(scan.RestartActivityCommand.CanExecute(null));
            scan.WatchEnabled = true;
            Assert.False(scan.RestartActivityCommand.CanExecute(null));
            var old = monitor.Checkpoint();
            monitor.Signal(old.Session, true); scan.RefreshActivityStatus();
            Assert.True(scan.ActivityCanOfferRestart);
            scan.IsBusy = true; Assert.False(scan.RestartActivityCommand.CanExecute(null));
            scan.RestartActivityCommand.Execute(null);
            Assert.Equal(old.Session, monitor.Checkpoint().Session);
            scan.IsBusy = false; scan.RestartActivityCommand.Execute(null);
            Assert.NotEqual(old.Session, monitor.Checkpoint().Session);
            Assert.Equal(FolderActivityReviewState.Reconnected, scan.ActivityReviewState);
            Assert.True(scan.ActivityNeedsReview); Assert.True(scan.RefreshActivityCommand.CanExecute(null));
            Assert.Null(scan.LastResult); Assert.False(scan.IsBusy);
            Assert.False(scan.RestartActivityCommand.CanExecute(null));
            scan.CompleteActivityScan(old, true);
            Assert.Equal(FolderActivityReviewState.Reconnected, scan.ActivityReviewState);
            var current = scan.BeginActivityScan(); scan.CompleteActivityScan(current, false);
            Assert.True(scan.ActivityNeedsReview);
            scan.CompleteActivityScan(scan.BeginActivityScan(), true);
            Assert.Equal(FolderActivityReviewState.Watching, scan.ActivityReviewState);
            Assert.False(scan.ActivityNeedsReview);
            scan.DisposeActivityMonitor();
            Assert.False(scan.RestartActivityCommand.CanExecute(null));
        }
        finally { scan.DisposeActivityMonitor(); }
    }

    [Fact]
    public void ReactivationFailureCanBeRetriedWhenTheFolderBecomesAvailable()
    {
        var monitor = new FolderActivityMonitor(); var scan = ActivityScanModel(monitor);
        var target = Path.Combine(_root, "watch-target"); Directory.CreateDirectory(target);
        try
        {
            scan.SelectFolder(target); scan.WatchEnabled = true;
            monitor.Signal(monitor.Checkpoint().Session, true); scan.RefreshActivityStatus();
            Directory.Delete(target); // Empty fixture only; no original user folder is involved.
            scan.RestartActivityCommand.Execute(null);
            Assert.Equal(FolderActivityReviewState.Interrupted, scan.ActivityReviewState);
            Assert.Contains("No se pudo reactivar", scan.ActivityStatus);
            Assert.True(scan.WatchEnabled); Assert.True(scan.RestartActivityCommand.CanExecute(null));
            Assert.False(monitor.State.Running);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "intact.txt"), "untouched");
            scan.RestartActivityCommand.Execute(null);
            Assert.True(monitor.State.Running);
            Assert.Equal(FolderActivityReviewState.Reconnected, scan.ActivityReviewState);
            Assert.Equal("untouched", File.ReadAllText(Path.Combine(target, "intact.txt")));
            Assert.Null(scan.LastResult);
        }
        finally { scan.DisposeActivityMonitor(); }
    }

    [Fact]
    public async Task ReactivatedWatcherReceivesNativeEventsWithoutStartingAnAnalysis()
    {
        var monitor = new FolderActivityMonitor(); var scan = ActivityScanModel(monitor);
        try
        {
            scan.WatchEnabled = true;
            monitor.Signal(monitor.Checkpoint().Session, true); scan.RefreshActivityStatus();
            scan.RestartActivityCommand.Execute(null);
            CreateFile("after-reconnect.txt", "native positive control");
            await WaitForActivity(monitor); scan.RefreshActivityStatus();
            Assert.Equal(FolderActivityReviewState.Reconnected, scan.ActivityReviewState);
            Assert.True(scan.ActivityNeedsReview); Assert.False(scan.IsBusy); Assert.Null(scan.LastResult);
        }
        finally { scan.DisposeActivityMonitor(); }
    }
}
