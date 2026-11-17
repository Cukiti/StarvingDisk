using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void FilteringWarnsAboutHiddenSelectionsAndCanClearThemWithoutChangingFiles()
    {
        var preferences = PreferenceStore();
        var projects = new ProjectStore(Path.Combine(_root, "projects.json"));
        var actions = new FileActionService(_store, preferences, projects);
        var impact = new ImpactPreviewService();
        var history = new HistoryStore(Path.Combine(_root, "history.json"));
        var organizer = new DocumentOrganizerService();
        var scan = new StarvingDisk.ViewModels.ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
            new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), _store, preferences, projects);
        scan.SelectFolder(_root);
        var vm = new StarvingDisk.ViewModels.MainViewModel(_store, new ReminderService(_store), new StarvingDisk.ViewModels.SettingsViewModel(_store), scan,
            new StarvingDisk.ViewModels.ActionViewModel(actions, impact, organizer, history), impact, organizer, history, actions, preferences, projects,
            new ProjectPlanService(actions, projects, Path.Combine(_root, "plans")));
        try
        {
            var file = CreateFile("keep-in-place.pdf"); file.SuggestedAction = SuggestedAction.MoveToDocuments; file.IsSafeSuggestion = true;
            vm.Receive(new StarvingDisk.ViewModels.ScanCompletedMessage([file], new ScanResult { FolderPath = _root, Files = [file] }));
            Assert.Equal(1, vm.SelectedCount);
            vm.SearchText = "no-match";
            Assert.Equal(0, vm.MatchingFilesCount); Assert.True(vm.HasHiddenSelection); Assert.Equal(1, vm.HiddenSelectedCount);
            vm.UnselectHiddenCommand.Execute(null);
            Assert.Equal(0, vm.SelectedCount); Assert.False(vm.HasHiddenSelection);
            vm.OpenReviewViewCommand.Execute("Large");
            Assert.Equal("Sin coincidencias de 100 MB o más", vm.EmptyListTitle);
            Assert.True(File.Exists(file.FullPath)); Assert.Equal(0, actions.UndoCount);
        }
        finally { CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default.UnregisterAll(vm); }
    }

    [Fact]
    public void PreviewDocumentDestinationMatchesTheFolderUsedByExecution()
    {
        var file = CreateFile("Lesson.pdf");
        file.SuggestedAction = SuggestedAction.MoveToDocuments;
        var actions = new FileActionService(_store, PreferenceStore());
        var destination = actions.GetDestinationFor(file);
        Assert.Equal(Path.Combine(_root, "PDF"), destination);
        var preview = new ImpactPreviewService().Build([file], false, actions.GetDestinationFor);
        Assert.Equal(destination, Assert.Single(preview.Items).DestinationFolder);
        var action = actions.ApplySuggestion(file);
        Assert.Equal(destination, Path.GetDirectoryName(action.ResultPath));
        Assert.True(File.Exists(action.ResultPath));
    }
}
