import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

content = content.replace(
    "private readonly ImpactPreviewService _impactService;",
    "private readonly ImpactPreviewService _impactService;\n    private readonly DocumentOrganizerService _documentOrganizer;\n    private readonly HistoryStore _historyStore;"
)

content = content.replace(
    """    public MainViewModel(
        SettingsStore settingsStore,
        ReminderService reminderService,
        SettingsViewModel settingsViewModel,
        ScanViewModel scanViewModel,
        ActionViewModel actionViewModel,
        ImpactPreviewService impactService)""",
    """    public MainViewModel(
        SettingsStore settingsStore,
        ReminderService reminderService,
        SettingsViewModel settingsViewModel,
        ScanViewModel scanViewModel,
        ActionViewModel actionViewModel,
        ImpactPreviewService impactService,
        DocumentOrganizerService documentOrganizer,
        HistoryStore historyStore)"""
)

content = content.replace(
    "_impactService = impactService;",
    "_impactService = impactService;\n        _documentOrganizer = documentOrganizer;\n        _historyStore = historyStore;"
)

# And OrganizeDocuments calls OrganizeFolder, let's fix it to call ActionVM.OrganizeFolderCommand
content = content.replace(
    "private void OrganizeDocuments() => OrganizeFolder();",
    "private void OrganizeDocuments()\n    {\n        if (ActionVM.OrganizeFolderCommand.CanExecute(null))\n            ActionVM.OrganizeFolderCommand.Execute(null);\n    }"
)

# Also fix CreateFolderAndMove which uses _actionService
# Actually _actionService is missing too! Let's inject it.
content = content.replace(
    "private readonly HistoryStore _historyStore;",
    "private readonly HistoryStore _historyStore;\n    private readonly FileActionService _actionService;"
)
content = content.replace(
    "HistoryStore historyStore)",
    "HistoryStore historyStore,\n        FileActionService actionService)"
)
content = content.replace(
    "_historyStore = historyStore;",
    "_historyStore = historyStore;\n        _actionService = actionService;"
)

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
