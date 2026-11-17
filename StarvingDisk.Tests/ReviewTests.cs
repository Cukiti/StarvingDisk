using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private FilePreferenceStore PreferenceStore() => new(Path.Combine(_root, "preferences.json"));

    [Fact]
    public void DecisionsPersistAcrossInstancesAndAreCaseInsensitive()
    {
        var file = CreateFile("Tesis.pdf");
        PreferenceStore().Set(file.FullPath, FileDecision.Protect);
        Assert.Equal(FileDecision.Protect, PreferenceStore().Load()[file.FullPath.ToUpperInvariant()]);
        PreferenceStore().Set(file.FullPath.ToLowerInvariant(), FileDecision.None);
        Assert.Empty(PreferenceStore().Load());
    }

    [Fact]
    public void SavingGeneralSettingsCannotOverwriteFileDecisions()
    {
        var file = CreateFile("Tesis.pdf");
        PreferenceStore().Set(file.FullPath, FileDecision.Keep);
        _store.Save(new AppSettings());
        Assert.Equal(FileDecision.Keep, PreferenceStore().Load()[file.FullPath]);
    }

    [Fact]
    public void KeepPreventsDeletionThroughEveryEntryPointWithoutBlockingOrganization()
    {
        var file = CreateFile("setup.exe");
        file.SuggestedAction = SuggestedAction.Trash;
        var preferences = PreferenceStore();
        preferences.Set(file.FullPath, FileDecision.Keep);
        var actions = new FileActionService(_store, preferences);
        Assert.Throws<InvalidOperationException>(() => actions.ApplySuggestion(file));
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(file.FullPath));
        Assert.True(File.Exists(file.FullPath));
        var moved = actions.MoveFile(file.FullPath, Path.Combine(_root, "destino"));
        Assert.True(File.Exists(moved.ResultPath));
        Assert.Equal(FileDecision.Keep, preferences.Load()[moved.ResultPath]);
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(moved.ResultPath));
        actions.UndoLast();
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ProtectIsReloadedBeforeRawAndModelActions()
    {
        var file = CreateFile("tesis.pdf");
        file.SuggestedAction = SuggestedAction.MoveToDocuments;
        var preferences = PreferenceStore();
        var actions = new FileActionService(_store, preferences);
        preferences.Set(file.FullPath, FileDecision.Protect);
        Assert.Throws<InvalidOperationException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "destino")));
        Assert.Throws<InvalidOperationException>(() => actions.ApplySuggestion(file));
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(file.FullPath));
        Assert.Equal(0, actions.UndoCount);
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ProtectedDestinationCannotReceiveAnotherFile()
    {
        var file = CreateFile("tesis.pdf");
        var destination = Path.Combine(_root, "destino");
        var preferences = PreferenceStore();
        preferences.Set(Path.Combine(destination, file.Name), FileDecision.Protect);
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store, preferences).MoveFile(file.FullPath, destination));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ProtectAlsoBlocksUndoUntilDecisionIsReset()
    {
        var file = CreateFile("tesis.pdf");
        var preferences = PreferenceStore();
        var actions = new FileActionService(_store, preferences);
        var entry = actions.MoveFile(file.FullPath, Path.Combine(_root, "destino"));
        preferences.Set(entry.ResultPath, FileDecision.Protect);
        Assert.Throws<InvalidOperationException>(() => actions.UndoLast());
        Assert.Equal(1, actions.UndoCount);
        Assert.True(File.Exists(entry.ResultPath));
        preferences.Set(entry.ResultPath, FileDecision.None);
        actions.UndoLast();
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void KeepSurvivesUndoWithAnOriginalNameCollision()
    {
        var file = CreateFile("tesis.pdf");
        var preferences = PreferenceStore();
        preferences.Set(file.FullPath, FileDecision.Keep);
        var actions = new FileActionService(_store, preferences);
        actions.MoveFile(file.FullPath, Path.Combine(_root, "destino"));
        File.WriteAllText(file.FullPath, "otro archivo que no debe sobrescribirse");
        var restored = actions.UndoLast();
        Assert.NotNull(restored);
        var restoredPath = Path.Combine(_root, "tesis (1).pdf");
        Assert.True(File.Exists(restoredPath));
        Assert.Equal(FileDecision.Keep, preferences.Load()[restoredPath]);
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(restoredPath));
        Assert.Equal("otro archivo que no debe sobrescribirse", File.ReadAllText(file.FullPath));
    }

    [Theory]
    [InlineData("{invalid")]
    [InlineData("null")]
    [InlineData("{\"C:\\\\file.pdf\":99}")]
    public void UnreadableDecisionDataBlocksActionsAndIsNotReplaced(string json)
    {
        var file = CreateFile("tesis.pdf");
        var preferences = PreferenceStore();
        var path = Path.Combine(_root, "preferences.json");
        File.WriteAllText(path, json);
        var actions = new FileActionService(_store, preferences);
        Assert.Throws<InvalidOperationException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "destino")));
        Assert.Throws<InvalidOperationException>(() => preferences.Set(file.FullPath, FileDecision.Keep));
        Assert.Equal(json, File.ReadAllText(path));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public async Task KeepAndProtectSurviveRescanningAndDisableAutomaticDeletion()
    {
        var keep = CreateFile("setup.exe");
        var protect = CreateFile("datos.pdf");
        var preferences = PreferenceStore();
        preferences.Set(keep.FullPath, FileDecision.Keep);
        preferences.Set(protect.FullPath, FileDecision.Protect);
        _store.Save(new AppSettings
        {
            ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false
        });
        var vm = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences);
        vm.SelectFolder(_root);
        await vm.ScanAsync();
        Assert.NotNull(vm.LastResult);
        var kept = Assert.Single(vm.LastResult.Files, f => f.Name == keep.Name);
        Assert.Equal(FileDecision.Keep, kept.UserDecision);
        Assert.Equal(ReviewPriority.Keep, kept.ReviewPriority);
        Assert.NotEqual(SuggestedAction.Trash, kept.SuggestedAction);
        Assert.False(kept.IsSafeSuggestion);
        var protectedFile = Assert.Single(vm.LastResult.Files, f => f.Name == protect.Name);
        Assert.True(protectedFile.IsProtected);
        Assert.Equal(FileDecisionService.UserProtectionReason, protectedFile.ProtectionReason);
    }

    [Fact]
    public async Task BackgroundProbeHonorsKeepAndProtect()
    {
        var kept = CreateFile("setup.exe");
        var protectedFile = CreateFile("descarga.part");
        var preferences = PreferenceStore();
        preferences.Set(kept.FullPath, FileDecision.Keep);
        preferences.Set(protectedFile.FullPath, FileDecision.Protect);
        var result = await new BackgroundProbeService(preferences).ProbeAsync(_root, new AppSettings { ProtectRecentDays = 0 });
        Assert.NotNull(result);
        Assert.Equal(0, result.LikelyJunkCount);
    }

    [Fact]
    public void PriorityCategoryAndSearchFiltersIntersect()
    {
        var file = CreateFile("Universidad/tesis.pdf");
        var scanned = new FileItem
        {
            FullPath = file.FullPath, Name = file.Name, Extension = file.Extension,
            RelativePath = Path.Combine("Universidad", file.Name), Category = FileCategory.Documents,
            Reason = "Documento de la universidad"
        };
        Assert.True(FileReviewFilter.Matches(scanned, FileCategory.Documents, ReviewPriority.ProbablyImportant, "UNIVERSIDAD"));
        Assert.False(FileReviewFilter.Matches(scanned, FileCategory.Documents, ReviewPriority.ProbablyDisposable, "Universidad"));
        Assert.False(FileReviewFilter.Matches(scanned, FileCategory.Images, ReviewPriority.ProbablyImportant, "Universidad"));
        Assert.False(FileReviewFilter.Matches(scanned, FileCategory.Documents, ReviewPriority.ProbablyImportant, "factura"));
        Assert.True(FileReviewFilter.Matches(scanned, FileCategory.All, null, "  "));
        scanned.UserDecision = FileDecision.Keep;
        Assert.True(FileReviewFilter.Matches(scanned, FileCategory.All, ReviewPriority.Keep, "tesis"));
        Assert.False(FileReviewFilter.Matches(scanned, FileCategory.All, ReviewPriority.ConfirmedDisposable, null));
    }

    [Fact]
    public void KeepDoesNotOverrideExistingSystemProtection()
    {
        var file = CreateFile("desktop.ini");
        new ProtectionService().Apply([file], new AppSettings { ProtectRecentDays = 0 });
        FileDecisionService.Apply([file], new Dictionary<string, FileDecision> { [file.FullPath] = FileDecision.Keep });
        Assert.True(file.IsProtected);
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
    }

    [Fact]
    public void BrandUsesNewStorageForNewUsersAndLegacyStorageForExistingUsers()
    {
        var localRoot = Path.Combine(_root, "datos-locales");
        Assert.Equal(Path.Combine(localRoot, "StarvingDisk"), AppDataPaths.Resolve(localRoot));
        Directory.CreateDirectory(Path.Combine(localRoot, "LimpiaDescargas"));
        Assert.Equal(Path.Combine(localRoot, "LimpiaDescargas"), AppDataPaths.Resolve(localRoot));
        Assert.Equal("StarvingDisk", typeof(FileItem).Assembly.GetName().Name);
    }

    [Fact]
    public async Task ReviewCommandsImmediatelyUpdatePriorityFiltersAndPersistDecisions()
    {
        var file = CreateFile("tesis.pdf");
        var preferences = PreferenceStore();
        _store.Save(new AppSettings
        {
            ProtectRecentDays = 0, DetectInstalledSoftware = false,
            DetectCrossFolderDuplicates = false, EnableOcrHints = false
        });
        var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences);
        var history = new HistoryStore(Path.Combine(_root, "historial.json"));
        var actions = new FileActionService(_store, preferences);
        var impact = new ImpactPreviewService();
        var organizer = new DocumentOrganizerService();
        var actionVm = new ActionViewModel(actions, impact, organizer, history);
        var main = new MainViewModel(_store, new ReminderService(_store), new SettingsViewModel(_store),
            scan, actionVm, impact, organizer, history, actions, preferences);
        try
        {
            scan.SelectFolder(_root);
            await scan.ScanAsync();
            var item = Assert.Single(main.Files, f => f.FullPath == file.FullPath);
            Assert.True(main.ProtectFileCommand.CanExecute(item));
            main.ProtectFileCommand.Execute(item);
            Assert.True(item.IsProtected);
            Assert.False(item.CanApply);
            Assert.Equal(FileDecision.Protect, preferences.Load()[file.FullPath]);
            main.SelectedReviewFilter = Assert.Single(main.ReviewFilters, f => f.Priority == ReviewPriority.Keep);
            Assert.Contains(item, main.Files);
            main.ResetFileDecisionCommand.Execute(item);
            Assert.DoesNotContain(item, main.Files);
            Assert.False(item.IsProtected);
            main.KeepFileCommand.Execute(item);
            Assert.Contains(item, main.Files);
            Assert.False(item.IsSelected);
            Assert.Equal(FileDecision.Keep, item.Model.UserDecision);
            Assert.Equal("0 · Conservar", item.ReviewPriorityText);
            Assert.Equal("contenido de prueba", File.ReadAllText(file.FullPath));
        }
        finally { CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default.UnregisterAll(main); }
    }
}
