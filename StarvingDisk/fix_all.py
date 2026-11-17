import re
file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Fix GetFolderDisplayName
content = re.sub(r"\bGetFolderDisplayName\([^)]*\)", "ScanVM.FolderDisplayName", content)

# Replace variables if not prefixed by '\w.'
content = re.sub(r"(?<!\w\.)\bFolderDisplayName\b", "ScanVM.FolderDisplayName", content)
content = re.sub(r"(?<!\w\.)\bFolderPath\b", "ScanVM.FolderPath", content)
content = re.sub(r"(?<!\w\.)\bIsBusy\b", "ScanVM.IsBusy", content)
content = re.sub(r"(?<!\w\.)\bBusyText\b", "ScanVM.BusyText", content)
content = re.sub(r"(?<!\w\.)\bBusyTrustText\b", "ScanVM.BusyTrustText", content)
content = re.sub(r"(?<!\w\.)\bIsProgressIndeterminate\b", "ScanVM.IsProgressIndeterminate", content)
content = re.sub(r"(?<!\w\.)\bProgressValue\b", "ScanVM.ProgressValue", content)
content = re.sub(r"(?<!\w\.)\bSelectFolder\b", "ScanVM.SelectFolder", content)
content = re.sub(r"(?<!\w\.)\bScanCommand\b", "ScanVM.ScanCommand", content)

# Fix CleanupSession object initializer
content = content.replace("ScanVM.FolderPath = ScanVM.FolderPath,", "FolderPath = ScanVM.FolderPath,")
content = content.replace("ScanVM.FolderPath = ScanVM.ScanVM.FolderPath,", "FolderPath = ScanVM.FolderPath,")

# Any ScanVM.ScanVM. mistakes?
content = content.replace("ScanVM.ScanVM.", "ScanVM.")

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
