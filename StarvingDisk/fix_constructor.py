import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Fix constructor signature
old_constructor = """    public MainViewModel(
        SettingsStore settingsStore,
        ReminderService reminderService,
        SettingsViewModel settingsViewModel,
        ScanViewModel scanViewModel)"""

new_constructor = """    public ActionViewModel ActionVM { get; }

    public MainViewModel(
        SettingsStore settingsStore,
        ReminderService reminderService,
        SettingsViewModel settingsViewModel,
        ScanViewModel scanViewModel,
        ActionViewModel actionViewModel,
        ImpactPreviewService impactService)"""

content = content.replace(old_constructor, new_constructor)

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
