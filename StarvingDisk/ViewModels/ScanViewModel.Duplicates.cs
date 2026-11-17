using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using StarvingDisk.Models;

namespace StarvingDisk.ViewModels;

public partial class ScanViewModel
{
    [ObservableProperty] private DuplicateDetectionReport? _duplicateReport;
    public ObservableCollection<DuplicateIssue> DuplicateIssues { get; } = [];
    public string DuplicateStatusText => DuplicateReport is { } report
        ? $"Duplicados: {report.ConfirmedGroupCount} grupos verificados · {report.VerifiedFileCount} rutas leídas · " +
          (report.IsPartial ? $"búsqueda parcial, {report.TotalIssueCount} incidencias ({report.Issues.Count} muestras)."
              : "búsqueda completada en el alcance configurado.")
        : LastResult?.IncludesSubfolders == true
            ? "Duplicados: búsqueda no ejecutada en el inventario recursivo. Analiza una carpeta de primer nivel."
            : "Duplicados: búsqueda no ejecutada.";
    partial void OnDuplicateReportChanged(DuplicateDetectionReport? value)
    {
        DuplicateIssues.Clear();
        if (value is not null)
            foreach (var issue in value.Issues) DuplicateIssues.Add(issue);
        OnPropertyChanged(nameof(DuplicateStatusText));
    }
}
