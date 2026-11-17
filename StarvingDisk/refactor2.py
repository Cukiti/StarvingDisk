import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Fix constructor lines 204-206
content = content.replace("        ApplyFolderBranding(FolderPath, announceReady: true);\n        RefreshQuickFolderFlags(FolderPath);", "        ApplyFolderBranding(ScanVM.FolderPath, announceReady: true);")

# Remove OnFolderPathChanged
content = content.replace("    partial void OnFolderPathChanged(string value) => RefreshQuickFolderFlags(value);\n", "")

# Remove ApplyExternalFolder
content = re.sub(r"\s*public void ApplyExternalFolder\([\s\S]*?vista previa\.\"\);\s*}", "", content)

# Remove SelectFolder
content = re.sub(r"\s*/// <summary>Accesos rápidos / arrastrar carpeta / Examinar…</summary>\s*public void SelectFolder\([\s\S]*?NotifyActionCommands\(\);\s*}", "", content)

# Remove RefreshQuickFolderFlags
content = re.sub(r"\s*private void RefreshQuickFolderFlags\([\s\S]*?IsQuickDownloads = IsQuickDocuments = IsQuickDesktop = false;\s*}\s*}", "", content)

# Remove PathsEqual
content = re.sub(r"\s*private static bool PathsEqual\([\s\S]*?catch { return false; }\s*}", "", content)

# Remove OnIsBusyChanged
content = re.sub(r"\s*partial void OnIsBusyChanged\(bool value\)[\s\S]*?ApplyFolderBranding\(FolderPath, announceReady: false\);\s*}\s*}", "", content)

# Update ScanStartedMessage to set title
old_started = """    public void Receive(ScanStartedMessage message)
    {
        Files.Clear();
        _allItems.Clear();
        HasScanResults = false;
        StatusText = $"Escaneando «{message.FolderDisplayName}» · solo lectura · luego Organizar (Ctrl+O).";
        LastResultText = string.Empty;
    }"""
new_started = """    public void Receive(ScanStartedMessage message)
    {
        Files.Clear();
        _allItems.Clear();
        HasScanResults = false;
        StatusText = $"Escaneando «{message.FolderDisplayName}» · solo lectura · luego Organizar (Ctrl+O).";
        LastResultText = string.Empty;
        WindowTitleText = string.IsNullOrEmpty(message.FolderDisplayName)
            ? "StarvingDisk — trabajando…"
            : $"StarvingDisk — {message.FolderDisplayName} · trabajando…";
        NotifyActionCommands();
    }"""
content = content.replace(old_started, new_started)

# Update ScanCompletedMessage to set title and call ApplyFolderBranding
old_completed = """        SettingsVM.ShowSummaryView = _settings.PreferSummaryView;

        var safePreview = _impactService.Build(_allItems.Select(i => i.Model), safeOnly: true);"""
new_completed = """        SettingsVM.ShowSummaryView = _settings.PreferSummaryView;
        if (HasScanResults)
            UpdateSafeCta();
        else
            ApplyFolderBranding(ScanVM.FolderPath, announceReady: false);
        NotifyActionCommands();

        var safePreview = _impactService.Build(_allItems.Select(i => i.Model), safeOnly: true);"""
content = content.replace(old_completed, new_completed)

# Update Receive(FolderSelectedMessage)
old_fs = """    public void Receive(FolderSelectedMessage message)
    {
        StatusText = message.StatusOverride ?? StatusText;
    }"""
new_fs = """    public void Receive(FolderSelectedMessage message)
    {
        HasScanResults = false;
        SummaryCards.Clear();
        Files.Clear();
        _allItems = [];
        OrganizeReadyCount = 0;
        OrganizeButtonText = "Organizar carpeta";
        OrganizeHintText = string.Empty;
        OrganizeCtaVisible = true;
        LastResultText = string.Empty;
        OpenFolderButtonText = "Abrir carpeta";
        SummaryText = "Listo · escanea y organiza";
        UpdateSafeCta();
        ApplyFolderBranding(message.FolderPath, announceReady: false);
        RefreshEmptyListCopy();
        StatusText = message.StatusOverride
                     ?? $"Carpeta «{ScanVM.FolderDisplayName}» lista. Escanear (Ctrl+E) → Organizar (Ctrl+O).";
        NotifyActionCommands();
    }"""
content = content.replace(old_fs, new_fs)

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
