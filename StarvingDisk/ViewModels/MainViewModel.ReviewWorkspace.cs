using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    private void ReviewFromChanges(ScanResult scan)
    {
        if (!ScanVM.IsBusy && !ActionVM.IsExecuting && HasScanResults && ReferenceEquals(scan, ScanVM.LastResult))
            OpenReviewViewCommand.Execute("Changes");
    }
    private bool _updatingReviewFilters;
    private void SetRowSelection(IEnumerable<FileItemViewModel> rows, Func<FileItemViewModel, bool> value)
    {
        _batchingSelection = true;
        try { foreach (var row in rows) row.IsSelected = value(row); }
        finally { _batchingSelection = false; }
    }
    [ObservableProperty] private ReviewView _reviewView;
    [ObservableProperty] private FileSort _fileSort;
    [ObservableProperty] private FileDateFilter _dateFilter;
    [ObservableProperty] private int _matchingFilesCount;
    [ObservableProperty] private int _hiddenSelectedCount;
    public bool HasHiddenSelection => HiddenSelectedCount > 0;
    public string HiddenSelectionText => $"{HiddenSelectedCount} marcados fuera de esta vista";
    public IReadOnlyList<FileSortOption> SortOptions { get; } =
    [new(FileSort.Suggested, "Sugerencias"), new(FileSort.Largest, "Mayor tamaño"), new(FileSort.Oldest, "Modificación más antigua"),
        new(FileSort.OldestAccess, "Acceso más antiguo"), new(FileSort.Name, "Nombre A–Z")];
    public IReadOnlyList<FileDateFilterOption> DateFilters { get; } =
    [new(FileDateFilter.All, "Todas las fechas"), new(FileDateFilter.Modified90, "Modificación ≥ 90 días"),
        new(FileDateFilter.Modified365, "Modificación ≥ 365 días"), new(FileDateFilter.Accessed90, "Último acceso ≥ 90 días"),
        new(FileDateFilter.Accessed365, "Último acceso ≥ 365 días"), new(FileDateFilter.AccessUnknown, "Acceso sin fecha")];
    public bool ShowAccessEvidenceHint => FileSort == FileSort.OldestAccess ||
        DateFilter is FileDateFilter.Accessed90 or FileDateFilter.Accessed365 or FileDateFilter.AccessUnknown;

    public bool IsChangesView => ReviewView == ReviewView.Changes;
    public string ChangesViewHint => ChangesVM.IsBusy ? "Preparando la comparación del análisis actual…"
        : !ChangesVM.Report.Compared ? ChangesVM.Report.Status
        : $"{ChangesVM.Report.Added + ChangesVM.Report.Modified} archivos nuevos o con metadatos cambiados en el análisis. {ChangesVM.Reference}. Las rutas ausentes se consultan en Resumen. Este filtro no marca archivos para limpiar.";
    partial void OnReviewViewChanged(ReviewView value) { OnPropertyChanged(nameof(IsChangesView)); OnPropertyChanged(nameof(ChangesViewHint)); ApplyFilter(); }
    partial void OnFileSortChanged(FileSort value) { OnPropertyChanged(nameof(ShowAccessEvidenceHint)); ApplyFilter(); }
    partial void OnDateFilterChanged(FileDateFilter value) { OnPropertyChanged(nameof(ShowAccessEvidenceHint)); ApplyFilter(); }
    partial void OnHiddenSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasHiddenSelection));
        OnPropertyChanged(nameof(HiddenSelectionText));
    }

    [RelayCommand]
    private void OpenReviewView(string value)
    {
        if (!Enum.TryParse<ReviewView>(value, out var view) || !Enum.IsDefined(view)) return;
        _updatingReviewFilters = true;
        try
        {
            SearchText = "";
            SelectedCategory = FileCategory.All;
            SelectedReviewFilter = ReviewFilterChoices[0];
            SelectedProjectFilter = AllProjectsFilter;
            DateFilter = FileDateFilter.All;
            ReviewView = view;
            if (view is ReviewView.Large or ReviewView.Changes) FileSort = FileSort.Largest;
        }
        finally { _updatingReviewFilters = false; }
        ApplyFilter();
        ActiveSection = "AutoClean";
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void UnselectHidden()
    {
        var visible = Files.ToHashSet();
        _batchingSelection = true;
        try { foreach (var file in _allItems.Where(f => !visible.Contains(f))) file.IsSelected = false; }
        finally { _batchingSelection = false; }
        UpdateSelectionStats();
    }
}
