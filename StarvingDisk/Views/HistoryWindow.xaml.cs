using System.Windows;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.Views;

public partial class HistoryWindow : System.Windows.Window
{
    private readonly HistoryStore _store;
    private readonly FileActionService? _files;
    private readonly StarvingDisk.ViewModels.ActionViewModel? _actions;

    public HistoryWindow(HistoryStore store, FileActionService? files = null, StarvingDisk.ViewModels.ActionViewModel? actions = null)
    {
        InitializeComponent();
        _store = store;
        _files = files;
        _actions = actions;
        RecoveryButton.Visibility = files is not null && actions is not null ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            if (Owner?.Icon is not null)
                Icon = Owner.Icon;
        };
        Reload();
    }

    private void Reload()
    {
        var items = _store.Load()
            .Select(s => new HistoryRow(s))
            .ToList();
        HistoryList.ItemsSource = items;
        HistoryError.Text = _store.ReadError ?? "";
        HistoryError.Visibility = _store.ReadError is null ? Visibility.Collapsed : Visibility.Visible;
        var empty = items.Count == 0;
        EmptyPanel.Visibility = empty
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
        ClearButton.IsEnabled = !empty && _store.ReadError is null;
        ClearButton.Opacity = empty ? 0.45 : 1;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            "¿Vaciar el historial de organizaciones y limpiezas de este PC?\n\n" +
            "Se vacía este historial y su copia de seguridad. Los recibos de Recuperación se conservan. Tus archivos no se tocan.\n" +
            "Puedes seguir organizando con Ctrl+O en cualquier momento.",
            "Vaciar historial — StarvingDisk",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
            return;

        try { _store.Clear(); Reload(); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { HistoryError.Text = "No se pudo vaciar el historial: " + ex.Message; HistoryError.Visibility = Visibility.Visible; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Recovery_Click(object sender, RoutedEventArgs e)
    {
        if (_files is null || _actions is null) return;
        var window = new RecoveryWindow(new(_files, _actions)) { Owner = this };
        window.ShowDialog();
        _actions.RefreshUndoState();
    }

    private sealed class HistoryRow
    {
        public HistoryRow(CleanupSession s)
        {
            DateText = s.TimestampUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
            Summary = s.Summary;
            SpaceText = s.SpaceObservations is not { Count: > 0 } ? "Espacio libre no medido." :
                string.Join("\n", s.SpaceObservations.Select(VolumeSpaceText.Describe)) + "\n" + VolumeSpaceText.AttributionNote;
            FolderPath = s.FolderPath;
            IsDryRun = s.WasDryRun;
            IsOrganizeOnly = !s.WasDryRun && s.BytesTrashed == 0 && s.TrashedCount == 0 && s.MovedCount > 0;
            LiberatedText = s.WasDryRun
                ? "simulación"
                : s.DeletedPermanentlyCount > 0
                    ? ClassificationService.FormatBytes(s.BytesDeletedPermanently) + " lógicos"
                    : s.BytesTrashed > 0 || s.TrashedCount > 0
                    ? "Enviados: " + ClassificationService.FormatBytes(s.BytesTrashed)
                    : s.MovedCount > 0
                        ? s.MovedCount == 1 ? "1 organizado" : $"{s.MovedCount} organizados"
                        : "—";
            if (s.WasDryRun)
                CountsText = "simulación · sin cambios";
            else if (s.DeletedPermanentlyCount > 0)
                CountsText = $"{s.DeletedPermanentlyCount} de eliminación permanente";
            else if (s.TrashedCount == 0 && s.MovedCount > 0)
                CountsText = s.MovedCount == 1
                    ? "1 a subcarpetas"
                    : $"{s.MovedCount} a subcarpetas";
            else if (s.MovedCount == 0 && s.TrashedCount > 0)
                CountsText = s.TrashedCount == 1 ? "1 a papelera" : $"{s.TrashedCount} a papelera";
            else
                CountsText = $"{s.MovedCount} org. · {s.TrashedCount} papelera";

            if (!s.WasDryRun && s.FailedCount > 0)
                CountsText += $" · {s.FailedCount} fallos";
        }

        public string DateText { get; }
        public string Summary { get; }
        public string SpaceText { get; }
        public string FolderPath { get; }
        public string LiberatedText { get; }
        public string CountsText { get; }
        public bool IsOrganizeOnly { get; }
        public bool IsDryRun { get; }
    }
}
