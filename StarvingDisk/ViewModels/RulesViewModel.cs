using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;
using Microsoft.Win32;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace StarvingDisk.ViewModels;

public partial class RulesViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;

    public ObservableCollection<CustomRule> Rules { get; } = [];

    public IReadOnlyList<RuleTemplate> Templates { get; } = RuleTemplates.All;

    [ObservableProperty]
    private RuleTemplate? _selectedTemplate;

    public IReadOnlyList<ActionChoice> AvailableActions { get; } =
    [
        new(SuggestedAction.Review),
        new(SuggestedAction.Trash),
        new(SuggestedAction.MoveToDocuments),
        new(SuggestedAction.MoveToImages),
        new(SuggestedAction.MoveToVideos),
        new(SuggestedAction.MoveToMusic),
        new(SuggestedAction.MoveToArchives),
        new(SuggestedAction.MoveToCustom)
    ];

    public sealed record ActionChoice(SuggestedAction Value)
    {
        public string Label => ClassificationService.ActionEditorLabel(Value);
        public override string ToString() => Label;
    }

    public IReadOnlyList<FileCategory?> AvailableCategories { get; } =
    [
        null,
        FileCategory.Installers,
        FileCategory.Documents,
        FileCategory.Images,
        FileCategory.Media,
        FileCategory.Archives,
        FileCategory.Junk,
        FileCategory.Large,
        FileCategory.Old,
        FileCategory.Other
    ];

    [ObservableProperty]
    private CustomRule? _selectedRule;

    [ObservableProperty]
    private string _statusText = "Prioridad menor = se evalúa primero. Guarda y vuelve a escanear (Ctrl+E).";

    public RulesViewModel(SettingsStore store, AppSettings settings)
    {
        _store = store;
        _settings = settings;
        foreach (var rule in settings.Rules.OrderBy(r => r.Priority).ThenBy(r => r.Name))
            Rules.Add(Clone(rule));

        if (Rules.Count > 0)
            SelectedRule = Rules[0];

        SelectedTemplate = Templates.FirstOrDefault(t => t.Id == "default") ?? Templates.FirstOrDefault();
    }

    [RelayCommand]
    private void ApplyTemplate()
    {
        if (SelectedTemplate is null)
            return;

        var confirm = MessageBox.Show(
            $"¿Reemplazar las reglas actuales por la plantilla «{SelectedTemplate.Name}»?\n\n" +
            $"{SelectedTemplate.Description}\n\n" +
            "Luego pulsa Guardar y reescanea (Ctrl+E).\n" +
            "Organizar carpeta (Ctrl+O) sigue funcionando sin reglas · 100% local.",
            "Plantilla — StarvingDisk",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        Rules.Clear();
        foreach (var rule in SelectedTemplate.Rules)
            Rules.Add(Clone(rule));

        SelectedRule = Rules.FirstOrDefault();
        StatusText =
            $"Plantilla «{SelectedTemplate.Name}» cargada · Guardar · reescanea (Ctrl+E) · Organizar no depende de reglas.";
    }

    [RelayCommand]
    private void AddRule()
    {
        var rule = new CustomRule
        {
            Name = "Nueva regla",
            Pattern = "*",
            Action = SuggestedAction.MoveToCustom,
            DestinationPath = @"{Documents}\Organizado",
            IsSafe = true,
            Priority = Rules.Count == 0 ? 10 : Rules.Max(r => r.Priority) + 10
        };
        Rules.Add(rule);
        SelectedRule = rule;
        StatusText = "Regla añadida · configúrala y Guardar · Organizar (Ctrl+O) no depende de ella.";
    }

    [RelayCommand]
    private void RemoveRule()
    {
        if (SelectedRule is null)
            return;

        var idx = Rules.IndexOf(SelectedRule);
        Rules.Remove(SelectedRule);
        SelectedRule = Rules.Count == 0
            ? null
            : Rules[Math.Clamp(idx, 0, Rules.Count - 1)];
        StatusText = "Regla eliminada · Guardar para confirmar · Organizar sigue funcionando.";
    }

    [RelayCommand]
    private void BrowseDestination()
    {
        if (SelectedRule is null)
            return;

        var dialog = new OpenFolderDialog
        {
            Title = "Destino de la regla — StarvingDisk"
        };

        var current = PathTokens.Expand(SelectedRule.DestinationPath);
        if (Directory.Exists(current))
            dialog.InitialDirectory = current;

        if (dialog.ShowDialog() == true)
            SelectedRule.DestinationPath = dialog.FolderName;
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        var confirm = MessageBox.Show(
            "¿Restaurar las reglas por defecto?\n\nSe perderán cambios no guardados. Organizar carpeta (Ctrl+O) sigue funcionando sin reglas extra.",
            "Reglas por defecto — StarvingDisk",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        Rules.Clear();
        foreach (var rule in SettingsStore.CreateDefaultRules())
            Rules.Add(rule);
        SelectedRule = Rules.FirstOrDefault();
        StatusText = "Reglas por defecto cargadas · pulsa Guardar · Organizar no las necesita.";
    }

    [RelayCommand]
    private void Save()
    {
        foreach (var rule in Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Name))
                rule.Name = "Sin nombre";
            if (string.IsNullOrWhiteSpace(rule.Pattern))
                rule.Pattern = "*";
            if (rule.Action == SuggestedAction.MoveToCustom &&
                string.IsNullOrWhiteSpace(rule.DestinationPath))
            {
                StatusText = $"La regla «{rule.Name}» necesita carpeta destino.";
                SelectedRule = rule;
                return;
            }
        }

        try { _store.Update(settings => settings.Rules = Rules.Select(Clone).ToList()); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            StatusText = "No se guardaron las reglas. Los ajustes existentes se conservan; comprueba el archivo, permisos y espacio disponible antes de reintentar.";
            return;
        }
        _settings.Rules = Rules.Select(Clone).ToList();
        var enabled = _settings.Rules.Count(r => r.IsEnabled);
        StatusText =
            enabled == 0
                ? "Guardado · ninguna activa · Organizar (Ctrl+O) sigue listo · 100% local."
                : $"Guardado · {enabled} activas · reescanea (Ctrl+E) · Organizar no las necesita · 100% local.";
    }

    private static CustomRule Clone(CustomRule r) => new()
    {
        Id = r.Id,
        Name = r.Name,
        Pattern = r.Pattern,
        Extension = r.Extension,
        MinAgeDays = r.MinAgeDays,
        MinSizeBytes = r.MinSizeBytes,
        Action = r.Action,
        DestinationPath = r.DestinationPath,
        Category = r.Category,
        IsSafe = r.IsSafe,
        IsEnabled = r.IsEnabled,
        Priority = r.Priority
    };
}
