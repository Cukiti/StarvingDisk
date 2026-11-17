using System.Windows;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.Views;

public partial class PreviewWindow : System.Windows.Window
{
    public bool Confirmed { get; private set; }

    public PreviewWindow(ImpactPreview preview, string title, string subtitle, bool dryRun, bool exactDestinations = false)
    {
        InitializeComponent();
        DataContext = new PreviewWindowModel(preview, title, subtitle, dryRun, exactDestinations);
        Loaded += (_, _) =>
        {
            if (Owner?.Icon is not null)
                Icon = Owner.Icon;
        };
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        DialogResult = false;
        Close();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        DialogResult = true;
        Close();
    }
}

public sealed class PreviewWindowModel
{
    public ImpactPreview Preview { get; }
    public string Title { get; }
    public string WindowTitle { get; }
    public string Subtitle { get; }
    public string ConfirmLabel { get; }
    public string ConfirmToolTip { get; }
    public string CancelLabel { get; }
    public bool ShowConfirm { get; }
    public bool IsDryRun { get; }
    public string BadgeText { get; }
    public string Note { get; }
    public string KeyboardHint { get; }
    public string GroupsTitle { get; }
    /// <summary>Etiqueta de la métrica principal (prioriza organizar).</summary>
    public string PrimaryMetricLabel { get; }
    public string PrimaryMetricValue { get; }
    public string PrimaryMetricSub { get; }
    public string PrimaryMetricBrushKey { get; }
    public string SecondaryMetricLabel { get; }
    public string SecondaryMetricValue { get; }
    public string SecondaryMetricSub { get; }
    public string SecondaryMetricBrushKey { get; }
    public string TrashSizeText => ClassificationService.FormatBytes(Preview.BytesToTrash);
    public string MoveSizeText => ClassificationService.FormatBytes(Preview.BytesToMove);
    /// <summary>Tercera métrica: en solo-organizar destaca confianza, no «0 B liberables».</summary>
    public string LiberableMetricLabel { get; }
    public string LiberableText { get; }
    public string ProtectedText { get; }
    public string TotalActionsText
    {
        get
        {
            var trash = Preview.TrashCount;
            var move = Preview.MoveCount;
            var n = trash + move;
            if (n == 0) return "Sin acciones";
            if (trash == 0 && move > 0)
                return move == 1 ? "1 a organizar" : $"{move} a organizar";
            if (move == 0 && trash > 0)
                return trash == 1 ? "1 a papelera" : $"{trash} a papelera";
            return n == 1 ? "1 acción" : $"{n} acciones";
        }
    }

    public PreviewWindowModel(ImpactPreview preview, string title, string subtitle, bool dryRun, bool exactDestinations = false)
    {
        Preview = preview;
        Title = title;
        WindowTitle = string.IsNullOrWhiteSpace(title)
            ? "StarvingDisk"
            : title.Contains("StarvingDisk", StringComparison.Ordinal)
                ? title
                : $"{title} — StarvingDisk";
        Subtitle = subtitle;
        IsDryRun = dryRun;

        var onlyOrganize = preview.TrashCount == 0 && preview.MoveCount > 0;
        var onlyTrash = preview.TrashCount > 0 && preview.MoveCount == 0;

        BadgeText = dryRun
            ? "SIMULACIÓN · SIN CAMBIOS"
            : onlyOrganize
                ? "VISTA PREVIA · SOLO ORGANIZAR"
                : onlyTrash
                    ? "VISTA PREVIA · PAPELERA"
                    : "VISTA PREVIA · ORGANIZAR Y LIMPIAR";

        KeyboardHint = dryRun
            ? "Enter cierra · Esc también · 100% local"
            : onlyOrganize
                ? "Enter organiza · Esc cancela · Ctrl+Z · 100% local"
                : onlyTrash
                    ? "Enter a papelera · Esc cancela · Ctrl+Z · 100% local"
                    : "Enter confirma · Esc cancela · Ctrl+Z · 100% local";

        GroupsTitle = onlyOrganize
            ? "Reparto por carpeta destino"
            : onlyTrash
                ? "Qué va a la papelera"
                : dryRun
                    ? "Desglose de la simulación"
                    : "Reparto de la operación";

        // Tercera métrica: no mostrar «0 B liberables» cuando solo se organiza
        if (onlyOrganize)
        {
            LiberableMetricLabel = "Espacio libre tras aplicar";
            LiberableText = "No medido";
            ProtectedText = preview.ProtectedCount > 0
                ? $"{preview.ProtectedCount} protegidos · no se tocan"
                : "Solo mueve · Ctrl+Z deshace";
        }
        else
        {
            LiberableMetricLabel = "Espacio libre tras aplicar";
            LiberableText = "No medido";
            ProtectedText = preview.ProtectedCount > 0
                ? $"{preview.ProtectedCount} protegidos (no se tocan)"
                : "Sin protegidos en este lote";
        }

        // Métricas: organizar primero (promesa de producto), luego papelera.
        if (onlyTrash)
        {
            PrimaryMetricLabel = "A papelera";
            PrimaryMetricValue = preview.TrashCount.ToString();
            PrimaryMetricSub = ClassificationService.FormatBytes(preview.BytesToTrash);
            PrimaryMetricBrushKey = "Danger";
            SecondaryMetricLabel = "A ordenar";
            SecondaryMetricValue = preview.MoveCount.ToString();
            SecondaryMetricSub = ClassificationService.FormatBytes(preview.BytesToMove);
            SecondaryMetricBrushKey = "Accent";
        }
        else
        {
            PrimaryMetricLabel = onlyOrganize ? "A organizar" : "A ordenar";
            PrimaryMetricValue = preview.MoveCount.ToString();
            PrimaryMetricSub = ClassificationService.FormatBytes(preview.BytesToMove);
            PrimaryMetricBrushKey = "Accent";
            SecondaryMetricLabel = "A papelera";
            SecondaryMetricValue = preview.TrashCount.ToString();
            SecondaryMetricSub = onlyOrganize
                ? "nada se borra"
                : ClassificationService.FormatBytes(preview.BytesToTrash);
            SecondaryMetricBrushKey = "Danger";
        }

        // Simulación: botón "Entendido". Aplicación: confirmar solo si hay acciones.
        ShowConfirm = dryRun || preview.TrashCount + preview.MoveCount > 0;
        CancelLabel = dryRun ? "Cerrar" : "Cancelar";
        ConfirmLabel = dryRun
            ? "Entendido"
            : preview.TrashCount + preview.MoveCount == 0
                ? "Cerrar"
                : onlyTrash
                    ? "Enviar a papelera"
                    : onlyOrganize
                        ? "Organizar ahora"
                        : "Confirmar y aplicar";
        ConfirmToolTip = dryRun
            ? "Cierra la simulación · ningún archivo se ha tocado · 100% local"
            : onlyOrganize
                ? "Confirma la organización · no borra · Ctrl+Z deshace · 100% local"
                : onlyTrash
                    ? "Envía a la papelera de Windows · Ctrl+Z deshace · 100% local"
                    : "Aplica con vista previa · Ctrl+Z deshace · 100% local";
        Note = dryRun
            ? "Simulación · ningún archivo se modifica · confía antes de aplicar · 100% local."
            : onlyOrganize
                ? "Se mueven los archivos a los destinos indicados. Ctrl+Z deshace los movimientos verificables."
                : onlyTrash
                    ? "Enviar a la papelera no libera espacio todavía. Deshacer depende de que el archivo siga en ella."
                    : "Mover dentro del mismo disco no libera espacio. La papelera sigue ocupando espacio hasta vaciarla.";
        if (preview.MoveCount > 0) Note += exactDestinations
            ? " Un destino ocupado se rechaza. Entre unidades se verifica la copia antes de retirar el original."
            : " Si el nombre ya existe, se asignará otro sin sobrescribir.";
        if (preview.TrashCount > 0) Note += " Se verificará el reciclaje por archivo; las unidades no validadas se rechazan. Para liberar espacio debes vaciar la papelera desde Windows. Al vaciarla pierdes la posibilidad de deshacer este envío.";
        if (preview.ReviewedRecentCount > 0)
            Note += " Incluye un archivo modificado recientemente que elegiste revisar. Comprueba su ruta antes de confirmar.";
    }
}
