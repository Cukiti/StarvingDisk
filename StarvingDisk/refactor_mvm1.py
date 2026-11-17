import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Replace constructor injection to add ActionViewModel
content = content.replace(
    "public MainViewModel(\n        ScanViewModel scanViewModel,",
    "public ActionViewModel ActionVM { get; }\n\n    public MainViewModel(\n        ScanViewModel scanViewModel,\n        ActionViewModel actionViewModel,"
)

# Remove ImpactPreviewService, FileActionService, DocumentOrganizerService, HistoryStore injections
content = re.sub(r"\s*ImpactPreviewService impactService,", "", content)
content = re.sub(r"\s*FileActionService actionService,", "", content)
content = re.sub(r"\s*DocumentOrganizerService documentOrganizer,", "", content)
content = re.sub(r"\s*HistoryStore historyStore,", "", content)

# Remove private fields for those services
content = re.sub(r"private readonly ImpactPreviewService _impactService;\n", "", content)
content = re.sub(r"private readonly FileActionService _actionService;\n", "", content)
content = re.sub(r"private readonly DocumentOrganizerService _documentOrganizer;\n", "", content)
content = re.sub(r"private readonly HistoryStore _historyStore;\n", "", content)

# Remove assignments in constructor
content = re.sub(r"_impactService = impactService;\n\s*", "", content)
content = re.sub(r"_actionService = actionService;\n\s*", "", content)
content = re.sub(r"_documentOrganizer = documentOrganizer;\n\s*", "", content)
content = re.sub(r"_historyStore = historyStore;\n\s*", "", content)

# Add ActionVM assignment and message registrations
content = content.replace(
    "SettingsVM = settingsViewModel;",
    """SettingsVM = settingsViewModel;
        ActionVM = actionViewModel;

        WeakReferenceMessenger.Default.Register<RequestFilesMessage>(this, (r, m) =>
        {
            m.Reply(((MainViewModel)r)._allItems);
        });

        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(this, (r, m) =>
        {
            var vm = (MainViewModel)r;
            vm.ScanVM.IsBusy = true;
            vm.ScanVM.IsProgressIndeterminate = false;
            vm.ScanVM.ProgressValue = 0;
            vm.ScanVM.BusyText = m.BusyText;
            vm.ScanVM.BusyTrustText = m.BusyTrustText;
        });

        WeakReferenceMessenger.Default.Register<ActionProgressMessage>(this, (r, m) =>
        {
            var vm = (MainViewModel)r;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                vm.ScanVM.ProgressValue = m.ProgressValue;
                vm.ScanVM.BusyText = m.BusyText;
            });
        });

        WeakReferenceMessenger.Default.Register<ActionCompletedMessage>(this, (r, m) =>
        {
            var vm = (MainViewModel)r;
            vm.ReceiveActionCompleted(m);
        });"""
)

# Replace the giant chunk from RunActionsAsync down to CanUndo
# Wait, I'll just write a custom method for ReceiveActionCompleted inside the class
# And remove the Action methods.
# The easiest way to remove the methods is a block regex or string replace.
# Let's do it directly in C# using a script that searches for `private async Task RunActionsAsync` 
# and deletes it along with `Undo`, `CanUndo`, `EmptyTrash`, `OrganizeFolder`, `ApplySafe`, `DryRunSafe`, `ApplySelected`

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
