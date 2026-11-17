using CommunityToolkit.Mvvm.ComponentModel;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class FileItemViewModel : ObservableObject
{
    public FileItem Model { get; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isDetailsExpanded;

    public string PriorityChip => ((int)Model.ReviewPriority).ToString();
    public string IconKind => IconFor(Model);
    public static string IconFor(FileItem file) => file.IsProtected ? "shield" : file.Extension.ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" => "images",
        ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" => "video",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "archive",
        ".exe" or ".msi" or ".msix" or ".appx" => "system",
        _ => "documents"
    };

    public FileItemViewModel(FileItem model)
    {
        Model = model;
        _isSelected = model.IsSafeSuggestion && CanSelect && !model.IsInventoryOnly
                      && !model.IsProtected
                      && model.SuggestedAction != SuggestedAction.Review;
    }

    public string Name => Model.Name;
    public string ComparisonLocationText => Model.IsExternalComparisonReference
        ? "Copia externa · referencia de solo lectura, fuera de la selección de limpieza"
        : "Copia del análisis actual";
    public bool CanCompareDuplicates => DuplicateComparisonViewModel.HasGroupEvidence(this);
    public string FullPath => Model.FullPath;
    public string FolderPath => System.IO.Path.GetDirectoryName(Model.FullPath) ?? Model.FullPath;
    public string FolderName => System.IO.Path.GetFileName(FolderPath.TrimEnd(System.IO.Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : FolderPath;
    public string RelativePath => string.IsNullOrEmpty(Model.RelativePath) ? Model.Name : Model.RelativePath;
    public string ProjectText => Model.ProjectName is null ? "Sin proyecto" : $"Proyecto: {Model.ProjectName}";
    public string Extension => Model.Extension;
    public long SizeBytes => Model.SizeBytes;
    public string SizeText => ClassificationService.FormatBytes(Model.SizeBytes);
    public string StorageDetailsText => Model.StorageInfo is not { } storage
        ? "Tamaño lógico; asignación e identidad no disponibles."
        : $"Tamaño lógico: {SizeText}. " +
          (storage.AllocatedBytes is { } allocated ? $"Asignación informada: {ClassificationService.FormatBytes(allocated)}. " : "Asignación no disponible. ") +
          (storage.LinkCount is > 1 ? $"{storage.LinkCount} enlaces físicos comparten el archivo; no son copias independientes. " : "") +
          (storage.Identity is null ? storage.Issue ?? "Identidad no disponible." : "Identidad verificada al analizar; no equivale a espacio recuperable.");
    public FileCategory Category => Model.Category;
    public string CategoryText => ClassificationService.CategoryDisplayName(Model.Category);
    public SuggestedAction SuggestedAction => Model.SuggestedAction;
    public string ActionText
    {
        get
        {
            if (Model.UserDecision == FileDecision.ReviewLater && !Model.IsProtected) return "Revisar después";
            if (Model.IsInventoryOnly)
                return "Solo lectura";
            if (Model.IsProtected)
            {
                if (Model.Reason.Contains("Lista blanca", StringComparison.OrdinalIgnoreCase))
                    return "Lista blanca";
                if (Model.Reason.Contains("Reciente", StringComparison.OrdinalIgnoreCase))
                    return "Reciente";
                return "Protegido";
            }

            return Model.SuggestedAction == SuggestedAction.Trash
                ? "Propuesta: papelera"
                : ClassificationService.ActionDisplayName(Model.SuggestedAction, Model.CustomDestination);
        }
    }

    /// <summary>Color del badge de acción (lista avanzada).</summary>
    public string ActionAccentHex =>
        Model.IsProtected
            ? "#64748B"
            : IsSafeSuggestion
                ? "#047857"
                : Model.SuggestedAction == SuggestedAction.Review
                    ? "#B45309"
                    : "#1A6FBF";

    public string Reason => Model.Reason;
    public DateTime ModifiedLocal => Model.ModifiedUtc.ToLocalTime();
    public string AgeText => ClassificationService.FormatAge(DateTime.UtcNow - Model.ModifiedUtc);
    public string FileDatesText => $"Modificado el {ModifiedLocal:g} · " + (Model.AccessedUtc is { } access
        ? $"Último acceso registrado el {access.ToLocalTime():g}" : "Último acceso sin fecha disponible");
    public bool IsSafeSuggestion => Model.IsSafeSuggestion && CanSelect;
    public bool IsProtected => Model.IsProtected;
    public bool CanApply => CanSelect && Model.SuggestedAction != SuggestedAction.Review;
    public bool CanSelect => !Model.IsProtected && !Model.IsInventoryOnly && Model.UserDecision != FileDecision.ReviewLater;
    public bool CanSendToRecycleBin => (CanSelect || Model.CanReviewDespiteRecency) &&
                                      Model.UserDecision is not (FileDecision.Keep or FileDecision.Protect)
                                      && !Model.IsExternalComparisonReference;
    public string DecisionText => Model.UserDecision switch
    {
        FileDecision.Keep => "Conservar",
        FileDecision.Protect => "Protegido por ti",
        FileDecision.ReviewLater => "Revisar después",
        _ => Model.IsProtected ? "Protegido" : "Sin decisión guardada"
    };
    public string ReviewPriorityText => Model.ReviewPriority switch
    {
        ReviewPriority.Keep when !Model.IsProtected => "0 · Conservar",
        ReviewPriority.Keep => "0 · Protegido",
        ReviewPriority.ProbablyImportant => "25 · Probablemente importante",
        ReviewPriority.ProbablyDisposable => "75 · Probablemente prescindible",
        ReviewPriority.ConfirmedDisposable => "100 · Descartable confirmado",
        _ => "50 · No está claro"
    };
    public string ModifiedText => ModifiedLocal.ToString("dd/MM/yyyy HH:mm");

    public void Refresh()
    {
        IsSelected = false;
        OnPropertyChanged(string.Empty);
    }
}
