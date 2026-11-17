using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StarvingDisk.Views;

public partial class InputDialog : System.Windows.Window
{
    public string? ResultText { get; private set; }

    public InputDialog(string title, string prompt, string defaultValue = "")
    {
        InitializeComponent();
        Title = string.IsNullOrWhiteSpace(title)
            ? "Crear carpeta — StarvingDisk"
            : title.Contains("StarvingDisk", StringComparison.Ordinal)
                ? title
                : $"{title} — StarvingDisk";
        PromptText.Text = prompt;
        InputBox.Text = defaultValue;
        InputBox.SelectAll();
        Loaded += (_, _) =>
        {
            if (Owner?.Icon is not null)
                Icon = Owner.Icon;
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    private void InputBox_OnTextChanged(object sender, TextChangedEventArgs e) => ClearError();

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var text = InputBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowError("Escribe un nombre para la carpeta.");
            InputBox.Focus();
            return;
        }

        if (text.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            ShowError("Caracteres no válidos en Windows. Evita: \\ / : * ? \" < > |");
            InputBox.Focus();
            InputBox.SelectAll();
            return;
        }

        ResultText = text;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        InputBox.BorderBrush = (System.Windows.Media.Brush)FindResource("DangerBrush");
    }

    private void ClearError()
    {
        if (ErrorText.Visibility != Visibility.Visible)
            return;
        ErrorText.Text = string.Empty;
        ErrorText.Visibility = Visibility.Collapsed;
        InputBox.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
    }
}
