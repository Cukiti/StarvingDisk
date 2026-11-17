import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Fix duplicates
content = content.replace("""    [ObservableProperty]
    private string _heroTrustText = "Organizar no borra · deshacer siempre";

    [ObservableProperty]
    private string _heroTrustText = "Organizar no borra · deshacer siempre";""", """    [ObservableProperty]
    private string _heroTrustText = "Organizar no borra · deshacer siempre";""")

content = content.replace("""    [ObservableProperty]
    private string _heroBadgeAccentHex = "#3BA3FF";

    [ObservableProperty]
    private string _heroBadgeAccentHex = "#3BA3FF";""", """    [ObservableProperty]
    private string _heroBadgeAccentHex = "#3BA3FF";""")

# Update SettingsSnapshot
content = content.replace("_settings.WatchFolder = FolderPath;", "_settings.WatchFolder = ScanVM.FolderPath;")

# Update ApplyFolderBranding
content = content.replace("var name = GetFolderDisplayName(FolderPath);", "var name = ScanVM.FolderDisplayName;")
content = content.replace("var name = GetFolderDisplayName(_folderPath);", "var name = ScanVM.FolderDisplayName;")

# Remove OnFolderPathChanged
content = re.sub(r"\s*partial void OnFolderPathChanged\(string value\)[\s\S]*?WeakReferenceMessenger\.Default\.Send\(new FolderChangedMessage\(value, FolderDisplayName\)\);\s*}", "", content)

# Remove SelectFolder and ApplyExternalFolder
content = re.sub(r"\s*public void SelectFolder[\s\S]*?StatusText = statusOverride \?\? StatusText;\s*}", "", content)
content = re.sub(r"\s*public void ApplyExternalFolder[\s\S]*?StatusText = statusOverride \?\? StatusText;\s*}", "", content)


# Remove UseDownloadsFolder to PathsEqual
content = re.sub(r"\s*\[RelayCommand\]\s*private void UseDownloadsFolder\(\)[\s\S]*?catch { return false; }\s*}", "", content)

# Remove GetFolderDisplayName
content = re.sub(r"\s*private static string GetFolderDisplayName\(string path\)[\s\S]*?return string\.IsNullOrEmpty\(name\) \? path : name;\s*}", "", content)

# Remove GetDefaultDownloadsPath
content = re.sub(r"\s*private static string GetDefaultDownloadsPath\(\)[\s\S]*?\"Downloads\"\);\s*}", "", content)


# Remove ScanAsync and CanScan
content = re.sub(r"\s*private bool CanScan\(\) => !IsBusy;\s*\[RelayCommand\(CanExecute = nameof\(CanScan\)\)\]\s*private async Task ScanAsync\(\)[\s\S]*?finally\s*{\s*IsBusy = false;\s*}\s*}", "", content)

# Remove StopScan
content = re.sub(r"\s*\[RelayCommand\]\s*private void StopScan\(\)\s*{\s*_scanCts\?\.Cancel\(\);\s*}", "", content)

# Remove OpenFolderCommand
content = content.replace("""    [RelayCommand]
    private void OpenFolder()
    {
        if (string.IsNullOrWhiteSpace(ScanVM.FolderPath) || !Directory.Exists(ScanVM.FolderPath)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = ScanVM.FolderPath,
            UseShellExecute = true
        });
    }""", "")

# Add IRecipient methods at the end of the file before the last brace
methods = """

    public void Receive(FolderChangedMessage message)
    {
        ApplyFolderBranding();
    }

    public void Receive(FolderSelectedMessage message)
    {
        StatusText = message.StatusOverride ?? StatusText;
    }

    public void Receive(ScanStartedMessage message)
    {
        Files.Clear();
        _allItems.Clear();
        HasScanResults = false;
        StatusText = $"Escaneando «{message.FolderDisplayName}» · solo lectura · luego Organizar (Ctrl+O).";
        LastResultText = string.Empty;
    }

    public void Receive(ScanCompletedMessage message)
    {
        var mutable = message.Files;
        var result = message.Result;

        _allItems = mutable
            .OrderByDescending(f => f.IsSafeSuggestion)
            .ThenByDescending(f => f.SizeBytes)
            .Select(f => new FileItemViewModel(f))
            .ToList();

        foreach (var item in _allItems)
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileItemViewModel.IsSelected))
                    UpdateSelectionStats();
            };

        RebuildCategories();
        SelectedCategory = FileCategory.All;
        ApplyFilter();
        UpdateSelectionStats();
        HasScanResults = true;
        RebuildSummaryCards();
        UpdateSafeCta();
        SettingsVM.ShowSummaryView = _settings.PreferSummaryView;

        var safePreview = _impactService.Build(_allItems.Select(i => i.Model), safeOnly: true);
        var installedHits = _allItems.Count(i => i.Reason.StartsWith("Ya instalado", StringComparison.OrdinalIgnoreCase));
        var crossHits = _allItems.Count(i => i.Reason.StartsWith("Ya existe fuera", StringComparison.OrdinalIgnoreCase));
        var ocrHits = _allItems.Count(i => i.Reason.StartsWith("OCR:", StringComparison.OrdinalIgnoreCase));

        var folderName = ScanVM.FolderDisplayName;

        if (result.TotalFiles == 0)
        {
            SummaryText = "0 sueltos · impecable";
            StatusText =
                $"«{folderName}» impecable en el primer nivel. " +
                "Si ya hay PDF, Word, Apps… no hay nada más que hacer aquí. " +
                "Pulsa «Ver resultado» o elige otra carpeta · 100% local.";
        }
        else
        {
            var orgPart = OrganizeReadyCount > 0
                ? $" · {OrganizeReadyCount} a organizar"
                : "";
            SummaryText =
                $"{result.TotalFiles} archivos · {ClassificationService.FormatBytes(result.TotalBytes)}" +
                orgPart +
                $" · {result.Duration.TotalSeconds:0.0}s";
            var nextStep = OrganizeReadyCount > 0 && safePreview.BytesLiberable == 0
                ? " · siguiente: Organizar carpeta (Ctrl+O)"
                : OrganizeReadyCount > 0 && safePreview.BytesLiberable > 0
                    ? " · siguiente: Organizar (Ctrl+O) o Liberar lo seguro"
                    : safePreview.BytesLiberable > 0
                        ? " · siguiente: Liberar lo seguro"
                        : "";
            var orgLead = OrganizeReadyCount > 0
                ? OrganizeReadyCount == 1
                    ? "1 a organizar · "
                    : $"{OrganizeReadyCount} a organizar · "
                : "";
            StatusText =
                $"Escaneo listo · «{folderName}» · " +
                orgLead +
                $"{ClassificationService.FormatBytes(safePreview.BytesLiberable)} liberables · " +
                $"{safePreview.ProtectedCount} protegidos" +
                (installedHits + crossHits + ocrHits > 0
                    ? $" · inteligencia: {installedHits} instalados · {crossHits} dups · {ocrHits} OCR"
                    : "") +
                nextStep;
        }

        _trayTooltip?.Invoke(
            result.TotalFiles == 0
                ? $"StarvingDisk · {folderName} · impecable"
                : OrganizeReadyCount > 0
                    ? $"StarvingDisk · {OrganizeReadyCount} a organizar"
                    : $"StarvingDisk · {ClassificationService.FormatBytes(safePreview.BytesLiberable)} liberables");
    }
}
"""
content = content.rsplit("}", 1)[0] + methods

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
