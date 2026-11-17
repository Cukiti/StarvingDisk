import re
import os

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    lines = f.readlines()

new_lines = []
skip = False
brace_count = 0

methods_to_remove = [
    "private List<FileItem> GetSafeModels",
    "private async Task RunActionsAsync",
    "private void Undo",
    "private bool CanUndo",
    "private void OrganizeFolder",
    "private bool CanOrganizeFolder",
    "private void EmptyTrash",
    "private bool CanEmptyTrash",
    "private void DryRunSafe",
    "private void ApplySafe",
    "private bool CanApplySafe",
    "private void ApplySelected",
    "private bool CanApplySelected",
    "private static string BuildLastResultText",
    "private static string BuildSessionSummary",
    "public int UndoCount",  # This is a property, usually with [ObservableProperty]
    "public string UndoBadgeText",
    "public string UndoToolTip",
]

for i, line in enumerate(lines):
    if not skip:
        # Check if this line starts a method/property to remove
        start_remove = False
        for m in methods_to_remove:
            if m in line:
                start_remove = True
                break
        
        # Also check for [RelayCommand] or [ObservableProperty] right before it
        if "[RelayCommand" in line or "[ObservableProperty]" in line:
            # Look ahead to see if the next non-empty line is in methods_to_remove
            look_ahead = i + 1
            while look_ahead < len(lines) and lines[look_ahead].strip() == "":
                look_ahead += 1
            if look_ahead < len(lines):
                for m in methods_to_remove:
                    if m in lines[look_ahead]:
                        start_remove = True
                        break
        
        if start_remove:
            skip = True
            brace_count = line.count("{") - line.count("}")
            if "=>" in line and "{" not in line and "}" not in line: # one liner
                skip = False
            continue
            
    if skip:
        brace_count += line.count("{") - line.count("}")
        if brace_count <= 0:
            skip = False
        continue

    # Properties
    if "private int _undoCount;" in line or "private string _undoBadgeText" in line or "private string _undoToolTip" in line:
        # wait, we already filtered observable properties above if they matched [ObservableProperty].
        # But _undoCount is just the private field. Let's filter it explicitly.
        pass

    new_lines.append(line)

content = "".join(new_lines)
content = re.sub(r"\[ObservableProperty\]\s+private int _undoCount;", "", content)
content = re.sub(r"\[ObservableProperty\]\s+private string _undoBadgeText.*?;\n?", "", content)
content = re.sub(r"\[ObservableProperty\]\s+private string _undoToolTip.*?;\n?", "", content)
content = re.sub(r"private CancellationTokenSource\? _actionCts;", "", content)

receive_action_completed = """
    public void ReceiveActionCompleted(ActionCompletedMessage m)
    {
        ScanVM.IsBusy = false;
        ScanVM.BusyText = string.Empty;
        ScanVM.IsProgressIndeterminate = true;
        ScanVM.ProgressValue = 0;
        
        if (m.Cancelled && m.SuccessCount == 0 && m.FailedCount == 0)
        {
            NotifyActionCommands();
            return;
        }

        foreach (var item in m.ProcessedItems)
        {
            if (!File.Exists(item.FullPath))
                _allItems.Remove(item);
        }

        RebuildCategories();
        ApplyFilter();
        UpdateSelectionStats();
        RebuildSummaryCards();
        UpdateSafeCta();
        NotifyActionCommands();

        if (!string.IsNullOrEmpty(m.StatusText))
            StatusText = m.StatusText;
            
        if (!string.IsNullOrEmpty(m.SummaryText))
            SummaryText = m.SummaryText;
        else 
        {
            var remainingBytes = _allItems.Sum(i => i.SizeBytes);
            SummaryText = _allItems.Count == 0
                ? (m.SuccessCount > 0 ? "Organizado · 0 sueltos · Ver resultado" : "Carpeta limpia · 0 sueltos · Ver resultado")
                : $"{_allItems.Count} sueltos · {ClassificationService.FormatBytes(remainingBytes)}" +
                  (OrganizeReadyCount > 0 ? $" · {OrganizeReadyCount} a organizar" : "");
        }

        if (m.WasSafeBatch && m.SuccessCount > 0 && _allItems.Count > 0)
        {
            SettingsVM.ShowSummaryView = true;
        }
        else if (m.SuccessCount > 0 && _allItems.Count == 0)
        {
            SettingsVM.ShowSummaryView = true;
        }

        if (!string.IsNullOrEmpty(m.TrayTooltip))
            _trayTooltip?.Invoke(m.TrayTooltip);

        if (!string.IsNullOrEmpty(m.BalloonTitle) && !string.IsNullOrEmpty(m.BalloonText))
            _probeBalloon?.Invoke(m.BalloonTitle, m.BalloonText);
            
        // If it was just an undo action that updated state, it shouldn't have status override
    }
"""

# Insert ReceiveActionCompleted before the last brace
last_brace_idx = content.rfind("}")
content = content[:last_brace_idx] + receive_action_completed + "\n}"

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
