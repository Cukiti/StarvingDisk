using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;
using System.IO;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private (MainViewModel Main, ScanViewModel Scan) OutcomeContext()
    {
        var context = BatchContext();
        var preferences = PreferenceStore(); var projects = new ProjectStore(Path.Combine(_root, "outcome-projects.json"));
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root);
        return (new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store), scan,
            context.View, new ImpactPreviewService(), new DocumentOrganizerService(), context.History,
            context.Actions, preferences, projects), scan);
    }

    private static async Task DisposeOutcome(MainViewModel main, ScanViewModel scan)
    {
        WeakReferenceMessenger.Default.UnregisterAll(main);
        main.MapVM.Dispose(); main.ChangesVM.Dispose(); scan.DisposeActivityMonitor();
        await main.ChangesVM.PendingLoad;
    }

    [Theory]
    [InlineData("review")]
    [InlineData("protected")]
    [InlineData("keep")]
    [InlineData("later")]
    [InlineData("inventory")]
    [InlineData("trash-proposal")]
    public async Task NoApplicableSuggestionDoesNotCertifyThatPresentFilesAreCleanOrOrganized(string state)
    {
        var file = CreateFile("pending.dat");
        if (state == "protected") file.IsProtected = true;
        if (state == "keep") file.UserDecision = FileDecision.Keep;
        if (state == "later") file.UserDecision = FileDecision.ReviewLater;
        if (state == "trash-proposal") file.SuggestedAction = SuggestedAction.Trash;
        if (state == "inventory") file = new FileItem { FullPath = file.FullPath, Name = file.Name, Extension = file.Extension, IsInventoryOnly = true };
        var context = OutcomeContext();
        try
        {
            var result = new ScanResult { FolderPath = _root, Files = [file], IncludesSubfolders = state == "inventory" };
            context.Scan.LastResult = result;
            context.Main.Receive(new ScanCompletedMessage([file], result));
            await context.Main.ChangesVM.PendingLoad;
            Assert.Equal("Archivos pendientes de revisión", context.Main.SafeCtaText);
            Assert.Equal("REVISIÓN MANUAL", context.Main.HeroBadgeText);
            Assert.True(context.Main.ShowInventoryReviewNotice);
            Assert.Contains("protecciones", context.Main.SafeCtaSubtitle);
            Assert.Equal(1, context.Main.OverviewTotalCount); Assert.True(File.Exists(file.FullPath));
            Assert.DoesNotContain(context.Main.SummaryCards, card => card.Subtitle.Contains("Todo en orden") || card.Title == "Espacio liberable");
            Assert.DoesNotContain("impecable", context.Main.WindowTitleText);
            if (state == "inventory") Assert.Contains("inventario", context.Main.WindowTitleText);
        }
        finally { await DisposeOutcome(context.Main, context.Scan); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EmptyInventoryKeepsScopeAndOmissionsWithoutDeclaringTheFolderClean(bool partial, bool recursive)
    {
        var context = OutcomeContext();
        try
        {
            var result = new ScanResult { FolderPath = _root, Files = [], IncludesSubfolders = recursive,
                UnreadableCount = partial ? 1 : 0 };
            context.Scan.LastResult = result;
            context.Main.Receive(new ScanCompletedMessage([], result));
            await context.Main.ChangesVM.PendingLoad;
            // Rebuilding after a completed operation must not drop a partial/recursive title either.
            context.Main.ReceiveActionCompleted(new(false, 0, 0, [], "Sin cambios.", "", false, false));
            Assert.Equal("Sin archivos en el inventario actual", context.Main.SafeCtaText);
            Assert.Equal("INVENTARIO SIN ARCHIVOS", context.Main.HeroBadgeText);
            Assert.True(context.Main.ShowInventoryReviewNotice);
            context.Scan.IsBusy = true;
            Assert.False(context.Main.ShowInventoryReviewNotice);
            context.Scan.IsBusy = false;
            Assert.DoesNotContain("impecable", context.Main.WindowTitleText);
            Assert.DoesNotContain("todo en orden", context.Main.SummaryPanelTitle);
            Assert.DoesNotContain(context.Main.SummaryCards, card => card.Value is "Impecable" or "Hecha");
            Assert.Contains("cobertura", context.Main.SafeCtaSubtitle);
            if (recursive) Assert.Contains("inventario", context.Main.WindowTitleText);
            else if (partial) Assert.Contains("cobertura parcial", context.Main.WindowTitleText);
            else Assert.Contains("inventario sin archivos", context.Main.WindowTitleText);
        }
        finally { await DisposeOutcome(context.Main, context.Scan); }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task EmptyPostOperationInventoryDoesNotInventAnOrganizationOrCleaningResult(int successes, bool errors)
    {
        var context = OutcomeContext();
        try
        {
            var result = new ScanResult { FolderPath = _root, Files = [] };
            context.Scan.LastResult = result;
            context.Main.Receive(new ScanCompletedMessage([], result));
            await context.Main.ChangesVM.PendingLoad;
            context.Main.ReceiveActionCompleted(new(false, successes, errors ? 1 : 0, [],
                "Resultado verificado en el informe de la operación.", "", false, errors));
            Assert.Contains("inventario actual", context.Main.SummaryText);
            Assert.Contains("Actividad", context.Main.SummaryText);
            Assert.DoesNotContain("Organizado", context.Main.SummaryText);
            Assert.DoesNotContain("limpia", context.Main.SummaryText);
            Assert.DoesNotContain("liberado", context.Main.SummaryText);
            Assert.Equal("Resultado verificado en el informe de la operación.", context.Main.StatusText);
        }
        finally { await DisposeOutcome(context.Main, context.Scan); }
    }
}
