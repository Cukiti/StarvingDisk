using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    private bool _scanPresentationActive;

    private void CompleteScanPresentation()
    {
        if (!_scanPresentationActive) return;
        _scanPresentationActive = false;
        UpdateSafeCta();
        if (HasScanResults && ScanVM.LastResult is { } result && (result.IncludesSubfolders || result.IsPartial))
            WindowTitleText = $"StarvingDisk — {ScanVM.FolderDisplayName} · {(result.IncludesSubfolders ? "inventario" : "cobertura parcial")}";
        if (!HasScanResults)
        {
            HeroHeadline = "Análisis detenido · vuelve a analizar";
            SummaryText = "Sin análisis completo · puedes volver a intentarlo";
            RefreshEmptyListCopy();
        }
    }

    public string ActivityButtonText => ActionVM.IsExecuting ? "Actividad · en curso"
        : ActionVM.LastReport?.Failed > 0 ? $"Actividad · {ActionVM.LastReport.Failed} incidencias"
        : !string.IsNullOrWhiteSpace(ActionVM.LastReport?.Warning) ? "Actividad · aviso" : "Actividad";
    public int OverviewTotalCount => _allItems.Count;
    public bool ShowInventoryReviewNotice => HasScanResults && !ScanVM.IsBusy && OrganizeReadyCount == 0;
    public string SelectionCaption => SelectedCount == 0 ? "Sin selección" : $"{SelectedCount} marcados · {ClassificationService.FormatBytes(_allItems.Where(i => i.IsSelected).Sum(i => i.SizeBytes))}";
    public string OverviewSize => ClassificationService.FormatBytes(_allItems.Sum(i => i.SizeBytes));
    public string OverviewProtected => $"{_allItems.Count(i => i.IsProtected)} protegidos";
    public string OverviewProjects => $"{_allItems.Count(i => i.Model.ProjectId is not null)} en proyectos";

    private void RefreshPresentation()
    {
        MapVM.Reload(_allItems, ScanVM.FolderPath, ScanVM.LastResult);
        if (_allItems.Count == 0)
        {
            DocumentsCount = MediaCount = InstallersCount = ArchivesCount = OrganizableTotalCount = 0;
        }
        OnPropertyChanged(nameof(OverviewSize));
        OnPropertyChanged(nameof(OverviewTotalCount));
        OnPropertyChanged(nameof(OverviewProtected));
        OnPropertyChanged(nameof(OverviewProjects));
    }
}
