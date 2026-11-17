import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    lines = f.readlines()

# Delete orphaned blocks from 730 to 1126
# Wait, let's just find the start and end precisely instead of relying on line numbers that might have shifted.
# Start is after `SelectSafeVisible()` body ends.
# End is before `[RelayCommand]` of `OpenFile`.

start_idx = -1
end_idx = -1

for i, line in enumerate(lines):
    if "private void SelectSafeVisible()" in line:
        start_idx = i + 10 # approximate end of method, let's search for `}`
    if "[RelayCommand]" in line and i + 1 < len(lines) and "private void OpenFile(" in lines[i+1]:
        end_idx = i

for i in range(start_idx, end_idx):
    if lines[i].strip() == "}":
        start_idx = i + 1
        break

if start_idx != -1 and end_idx != -1 and start_idx < end_idx:
    del lines[start_idx:end_idx]

content = "".join(lines)

# Restore ImpactPreviewService
content = content.replace(
    "public MainViewModel(\n        ScanViewModel scanViewModel,\n        ActionViewModel actionViewModel,",
    "public MainViewModel(\n        ScanViewModel scanViewModel,\n        ActionViewModel actionViewModel,\n        ImpactPreviewService impactService,"
)

# Insert the field assignment if it's missing
if "private readonly ImpactPreviewService _impactService;" not in content:
    content = content.replace(
        "private readonly SettingsStore _settingsStore;",
        "private readonly SettingsStore _settingsStore;\n    private readonly ImpactPreviewService _impactService;"
    )

if "_impactService = impactService;" not in content:
    content = content.replace(
        "ActionVM = actionViewModel;",
        "ActionVM = actionViewModel;\n        _impactService = impactService;"
    )

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
