using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>
/// OCR local con Windows.Media.Ocr (sin nube). Solo imágenes.
/// </summary>
public sealed class LocalOcrService
{
    private static readonly HashSet<string> ImageExt =
    [
        ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".jfif"
    ];

    private static readonly (string Keyword, string Label, SuggestedAction Action, string Dest)[] Hints =
    [
        ("factura", "OCR: parece factura", SuggestedAction.MoveToCustom, @"{Documents}\Facturas"),
        ("invoice", "OCR: parece invoice", SuggestedAction.MoveToCustom, @"{Documents}\Facturas"),
        ("recibo", "OCR: parece recibo", SuggestedAction.MoveToCustom, @"{Documents}\Facturas"),
        ("receipt", "OCR: parece receipt", SuggestedAction.MoveToCustom, @"{Documents}\Facturas"),
        ("amazon", "OCR: pedido Amazon", SuggestedAction.MoveToCustom, @"{Documents}\Compras"),
        ("pedido", "OCR: parece pedido", SuggestedAction.MoveToCustom, @"{Documents}\Compras"),
        ("iban", "OCR: contiene IBAN", SuggestedAction.MoveToCustom, @"{Documents}\Facturas"),
        ("contrato", "OCR: parece contrato", SuggestedAction.MoveToCustom, @"{Documents}\Contratos"),
        ("contract", "OCR: parece contract", SuggestedAction.MoveToCustom, @"{Documents}\Contratos"),
        ("curriculum", "OCR: parece CV", SuggestedAction.MoveToCustom, @"{Documents}\CV"),
        ("curriculum vitae", "OCR: parece CV", SuggestedAction.MoveToCustom, @"{Documents}\CV"),
        ("résumé", "OCR: parece CV", SuggestedAction.MoveToCustom, @"{Documents}\CV"),
        ("resume", "OCR: parece CV", SuggestedAction.MoveToCustom, @"{Documents}\CV")
    ];

    public bool IsSupportedImage(string extension) =>
        ImageExt.Contains(extension.ToLowerInvariant());

    public async Task ApplyHintsAsync(
        IList<FileItem> files,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Limitar OCR: capturas y docs visuales recientes/medianos
        var targets = files
            .Where(f => !f.IsProtected && f.MatchedRuleName is null && f.UserDecision == FileDecision.None)
            .Where(f => IsSupportedImage(f.Extension))
            .Where(f => f.SizeBytes is > 8_000 and < 12_000_000)
            .Where(f =>
                f.Category is FileCategory.Images or FileCategory.Documents or FileCategory.Other ||
                f.Name.Contains("screen", StringComparison.OrdinalIgnoreCase) ||
                f.Name.Contains("captura", StringComparison.OrdinalIgnoreCase) ||
                f.Name.Contains("img", StringComparison.OrdinalIgnoreCase))
            // No pisar duplicados seguros ni basura
            .Where(f => f.Category is not (FileCategory.Junk or FileCategory.Duplicates))
            .OrderByDescending(f => f.SizeBytes)
            .Take(25)
            .ToList();

        if (targets.Count == 0)
            return;

        Windows.Media.Ocr.OcrEngine? engine = null;
        try
        {
            engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(
                         new Windows.Globalization.Language("es"))
                     ?? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(
                         new Windows.Globalization.Language("en"));
        }
        catch
        {
            return;
        }

        if (engine is null)
            return;

        foreach (var file in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"OCR: {file.Name}");

            try
            {
                var text = await ExtractTextAsync(engine, file.FullPath).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(text) || text.Length < 8)
                    continue;

                ApplyTextHints(file, text);
            }
            catch
            {
                // OCR falló para este archivo
            }
        }
    }

    private static async Task<string> ExtractTextAsync(Windows.Media.Ocr.OcrEngine engine, string path)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.Read);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        var softwareBitmap = await decoder.GetSoftwareBitmapAsync();
        var result = await engine.RecognizeAsync(softwareBitmap);
        return result.Text ?? string.Empty;
    }

    private static void ApplyTextHints(FileItem file, string text)
    {
        var lower = text.ToLowerInvariant();

        foreach (var (keyword, label, action, dest) in Hints)
        {
            if (!lower.Contains(keyword, StringComparison.Ordinal))
                continue;

            // No sobrescribir acciones ya muy específicas de reglas de usuario con destino custom
            // salvo que la actual sea genérica (imagen / review / move images)
            var canOverride =
                file.SuggestedAction is SuggestedAction.Review
                    or SuggestedAction.MoveToImages
                    or SuggestedAction.MoveToDocuments
                || string.IsNullOrEmpty(file.MatchedRuleName);

            if (!canOverride && file.SuggestedAction == SuggestedAction.MoveToCustom)
                return;

            file.SuggestedAction = action;
            file.Category = FileCategory.Documents;
            file.IsSafeSuggestion = true;
            file.Reason = label;
            if (action == SuggestedAction.MoveToCustom)
                file.CustomDestination = PathTokens.Expand(dest);
            return;
        }
    }
}
