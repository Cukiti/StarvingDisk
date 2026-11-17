using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.Views;

namespace StarvingDisk.ViewModels;

public partial class MainViewModel
{
    [RelayCommand]
    private async Task ReviewLocalOrganizationAsync()
    {
        if (ScanVM.IsBusy || ActionVM.IsExecuting || !HasScanResults || ScanVM.LastResult is not { } scan)
            return;

        var marked = _allItems.Where(file => file.IsSelected).ToArray();
        var candidates = LocalOrganizationPlanner.Prepare(marked.Select(file => file.Model));
        if (candidates.Length is < 1 or > LocalOrganizationPlanner.MaxFiles)
        {
            StatusText = $"Marca de 1 a {LocalOrganizationPlanner.MaxFiles} archivos elegibles de un análisis de carpeta. " +
                "La consulta omite archivos protegidos, vinculados, duplicados, marcados para papelera o con una decisión previa.";
            return;
        }

        var authorized = candidates.Select(candidate => marked.First(row => row.FullPath == candidate.SourcePath))
            .ToDictionary(row => row.FullPath, row => (View: row, File: JsonSerializer.SerializeToElement(row.Model).Deserialize<FileItem>()!),
                StringComparer.OrdinalIgnoreCase);
        var owner = System.Windows.Application.Current.MainWindow;
        var window = new LocalOrganizationWindow(scan.FolderPath, candidates, marked.Length - candidates.Length)
        {
            Owner = owner
        };
        if (window.ShowDialog() != true) return;
        if (ScanVM.IsBusy || ActionVM.IsExecuting || !ReferenceEquals(ScanVM.LastResult, scan))
        {
            StatusText = "Cambió el inventario. Vuelve a preparar la propuesta desde el análisis actual.";
            return;
        }

        var proposals = window.SelectedProposals;
        var destinations = proposals.ToDictionary(proposal => proposal.SourcePath, proposal => proposal.DestinationPath,
            StringComparer.OrdinalIgnoreCase);
        var requests = proposals.Select(proposal =>
        {
            var request = authorized[proposal.SourcePath];
            request.File.SuggestedAction = SuggestedAction.MoveToCustom;
            request.File.CustomDestination = Path.GetDirectoryName(proposal.DestinationPath);
            request.File.IsSafeSuggestion = false;
            return request;
        }).ToArray();
        bool IsCurrent() => !ScanVM.IsBusy && ReferenceEquals(ScanVM.LastResult, scan) &&
            requests.All(request => _allItems.Contains(request.View) && LocalOrganizationPlanner.IsEligible(request.View.Model));
        if (!IsCurrent())
        {
            StatusText = "Cambió la selección o su elegibilidad. Vuelve a consultar el inventario.";
            return;
        }
        await ActionVM.ReviewLocalOrganizationAsync(scan.FolderPath, requests, destinations, preview =>
        {
            var confirmation = new PreviewWindow(preview, "Confirmar organización asistida",
                "Revisa cada origen y destino. Las carpetas se crearán al aplicar los movimientos. Ctrl+Z deshace el último cambio.",
                dryRun: false, exactDestinations: true) { Owner = owner };
            return confirmation.ShowDialog() == true && confirmation.Confirmed && IsCurrent();
        });
    }
}
