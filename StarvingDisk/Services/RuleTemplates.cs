using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class RuleTemplate
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<CustomRule> Rules { get; init; }
}

public static class RuleTemplates
{
    public static IReadOnlyList<RuleTemplate> All { get; } =
    [
        new RuleTemplate
        {
            Id = "minimal",
            Name = "Mínimo",
            Description = "Propone revisar instaladores antiguos; no preselecciona eliminaciones.",
            Rules =
            [
                Rule("Instaladores setup viejos", "*setup*", ".exe", 30, SuggestedAction.Trash, FileCategory.Installers, 10),
                Rule("Instaladores MSI viejos", "*", ".msi", 30, SuggestedAction.Trash, FileCategory.Installers, 11)
            ]
        },
        new RuleTemplate
        {
            Id = "freelance",
            Name = "Freelance / facturas",
            Description = "Facturas, presupuestos, contratos y capturas organizadas en Documentos.",
            Rules =
            [
                RuleCustom("Facturas", "*factura*", ".pdf", null, @"{Documents}\Facturas", FileCategory.Documents, 10),
                RuleCustom("Invoices", "*invoice*", ".pdf", null, @"{Documents}\Facturas", FileCategory.Documents, 11),
                RuleCustom("Presupuestos", "*presupuesto*", ".pdf", null, @"{Documents}\Presupuestos", FileCategory.Documents, 12),
                RuleCustom("Contratos", "*contrato*", ".pdf", null, @"{Documents}\Contratos", FileCategory.Documents, 13),
                Rule("Capturas", "Screenshot*", null, null, SuggestedAction.MoveToImages, FileCategory.Images, 20),
                Rule("Instaladores viejos", "*setup*", ".exe", 30, SuggestedAction.Trash, FileCategory.Installers, 40)
            ]
        },
        new RuleTemplate
        {
            Id = "student",
            Name = "Estudiante",
            Description = "Apuntes, PDFs, CV y capturas. Menos agresivo con instaladores.",
            Rules =
            [
                RuleCustom("Apuntes PDF", "*apuntes*", ".pdf", null, @"{Documents}\Apuntes", FileCategory.Documents, 10),
                RuleCustom("Trabajos", "*trabajo*", ".pdf", null, @"{Documents}\Trabajos", FileCategory.Documents, 11),
                RuleCustom("CV", "*cv*", ".pdf", null, @"{Documents}\CV", FileCategory.Documents, 12),
                Rule("Imágenes", "*", ".png", null, SuggestedAction.MoveToImages, FileCategory.Images, 30, isSafe: false),
                Rule("Instaladores MSI 60d", "*", ".msi", 60, SuggestedAction.Trash, FileCategory.Installers, 40)
            ]
        },
        new RuleTemplate
        {
            Id = "gamer",
            Name = "Gamer",
            Description = "Revisa instaladores y comprimidos antiguos; organiza replays con vista previa.",
            Rules =
            [
                Rule("Setup juegos", "*setup*", ".exe", 14, SuggestedAction.Trash, FileCategory.Installers, 10),
                Rule("Installers", "*install*", ".exe", 14, SuggestedAction.Trash, FileCategory.Installers, 11),
                Rule("Launcher", "*launcher*", ".exe", 21, SuggestedAction.Trash, FileCategory.Installers, 12),
                Rule("ZIPs viejos", "*", ".zip", 30, SuggestedAction.Trash, FileCategory.Archives, 20, isSafe: false),
                Rule("RARs viejos", "*", ".rar", 30, SuggestedAction.Trash, FileCategory.Archives, 21, isSafe: false),
                RuleCustom("Replays", "*replay*", null, null, @"{Videos}\Replays", FileCategory.Media, 30, isSafe: false)
            ]
        },
        new RuleTemplate
        {
            Id = "default",
            Name = "Completo (por defecto)",
            Description = "Pack equilibrado: facturas, CV, capturas e instaladores de 30 días.",
            Rules = SettingsStore.CreateDefaultRules()
        }
    ];

    private static CustomRule Rule(
        string name,
        string pattern,
        string? ext,
        int? minAge,
        SuggestedAction action,
        FileCategory category,
        int priority,
        bool isSafe = true) => new()
    {
        Name = name,
        Pattern = pattern,
        Extension = ext,
        MinAgeDays = minAge,
        Action = action,
        Category = category,
        Priority = priority,
        IsSafe = isSafe && action is not (SuggestedAction.Trash or SuggestedAction.KeepNewestDuplicate),
        IsEnabled = true
    };

    private static CustomRule RuleCustom(
        string name,
        string pattern,
        string? ext,
        int? minAge,
        string dest,
        FileCategory category,
        int priority,
        bool isSafe = true) => new()
    {
        Name = name,
        Pattern = pattern,
        Extension = ext,
        MinAgeDays = minAge,
        Action = SuggestedAction.MoveToCustom,
        DestinationPath = dest,
        Category = category,
        Priority = priority,
        IsSafe = isSafe,
        IsEnabled = true
    };
}
