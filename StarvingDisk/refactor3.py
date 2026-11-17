import re
file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Delete ScanAsync and CanScan
content = re.sub(r"\s*\[RelayCommand\(CanExecute = nameof\(CanScan\)\)\]\s*private async Task ScanAsync\(\)[\s\S]*?private bool CanScan\(\) => !IsBusy;\s*", "\n\n", content)

# Update CancelScan
content = content.replace("""_scanCts?.Cancel();
        _actionCts?.Cancel();
        BusyText = "Cancelando… · lo ya aplicado se deshace con Ctrl+Z";
        BusyTrustText = "Cancelación segura · 100% local · sin nube";""", 
"""if (ScanVM.StopScanCommand.CanExecute(null))
            ScanVM.StopScanCommand.Execute(null);
        _actionCts?.Cancel();
        ScanVM.BusyText = "Cancelando… · lo ya aplicado se deshace con Ctrl+Z";
        ScanVM.BusyTrustText = "Cancelación segura · 100% local · sin nube";""")

# Update ApplyFolderBranding
content = content.replace("""    public void Receive(FolderChangedMessage message)
    {
        ApplyFolderBranding();
    }""", 
"""    public void Receive(FolderChangedMessage message)
    {
        ApplyFolderBranding(message.FolderPath ?? ScanVM.FolderPath, announceReady: false);
    }""")

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
