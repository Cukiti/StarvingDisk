using System.IO;
using System.Windows;
using System.Windows.Input;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using ToolTipIcon = System.Windows.Forms.ToolTipIcon;
using DragEventArgs = System.Windows.DragEventArgs;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using Keyboard = System.Windows.Input.Keyboard;

namespace StarvingDisk;

public partial class MainWindow : System.Windows.Window
{
    private readonly ThemeService _themeService = new();
    private readonly System.Windows.Threading.DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private TrayController? _tray;
    private BackgroundProbeScheduler? _probeScheduler;
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    public MainWindow() : this(true) { }

    public MainWindow(bool initializeRuntime)
    {
        var model = CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<MainViewModel>()!;
        _themeService.Apply(model.SettingsVM.Theme);
        InitializeComponent();
        DataContext = model;
        model.SettingsVM.PropertyChanged += OnAppearanceChanged;
        model.PropertyChanged += OnPresentationChanged;
        model.FocusSearchRequested += FocusSearch;
        _feedbackTimer.Tick += (_, _) => { FeedbackCard.Visibility = Visibility.Collapsed; _feedbackTimer.Stop(); };
        Closed += (_, _) =>
        {
            _feedbackTimer.Stop();
            model.SettingsVM.PropertyChanged -= OnAppearanceChanged;
            model.PropertyChanged -= OnPresentationChanged;
            model.FocusSearchRequested -= FocusSearch;
            model.MapVM.Dispose();
            model.ChangesVM.Dispose();
            model.ApplicationsVM.Dispose();
            model.ScanVM.DisposeActivityMonitor();
            _themeService.Dispose();
        };
        TrySetWindowIcon();
        if (initializeRuntime)
        {
            Loaded += OnLoaded;
            Closed += OnClosed;
        }
    }

    private void FocusSearch() => Dispatcher.BeginInvoke(() =>
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }, System.Windows.Threading.DispatcherPriority.Loaded);

    private void OnAppearanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Theme)) _themeService.Apply(ViewModel.SettingsVM.Theme);
    }

    private void OnPresentationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.StatusText) || !IsLoaded) return;
        FeedbackCard.Visibility = Visibility.Visible;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void DismissFeedback(object sender, RoutedEventArgs e)
    {
        FeedbackCard.Visibility = Visibility.Collapsed;
        _feedbackTimer.Stop();
    }

    private void Window_OnDragOver(object sender, DragEventArgs e)
    {
        if (ViewModel.ScanVM.IsBusy)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (TryGetDroppedFolder(e, out _))
        {
            e.Effects = DragDropEffects.Link;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_OnDrop(object sender, DragEventArgs e)
    {
        if (ViewModel.ScanVM.IsBusy)
        {
            e.Handled = true;
            return;
        }

        if (!TryGetDroppedFolder(e, out var folder) || folder is null)
            return;

        e.Handled = true;
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        ViewModel.ScanVM.SelectFolder(
            folder,
            $"Carpeta soltada: «{name}». Escanear (Ctrl+E) → Organizar (Ctrl+O) · vista previa · 100% local.");
    }

    private static bool TryGetDroppedFolder(DragEventArgs e, out string? folder)
    {
        folder = null;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return false;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            return false;

        var path = paths[0];
        if (Directory.Exists(path))
        {
            folder = path;
            return true;
        }

        // Si sueltan un archivo, usar su carpeta contenedora
        if (File.Exists(path))
        {
            folder = Path.GetDirectoryName(path);
            return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder);
        }

        return false;
    }

    private void FolderPathBox_OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box)
            box.SelectAll();
    }

    private void FolderPathBox_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox box || box.IsKeyboardFocusWithin)
            return;

        e.Handled = true;
        box.Focus();
        Keyboard.Focus(box);
    }

    private void FolderPathBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || ViewModel.ScanVM.IsBusy)
            return;

        e.Handled = true;
        // Confirma la ruta del TextBox al ViewModel y escanea
        if (sender is TextBox box)
        {
            var binding = box.GetBindingExpression(TextBox.TextProperty);
            binding?.UpdateSource();
        }

        if (ViewModel.ScanVM.ScanCommand.CanExecute(null))
            ViewModel.ScanVM.ScanCommand.Execute(null);
    }

    private void TrySetWindowIcon()
    {
        try
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (System.IO.File.Exists(path))
            {
                Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
                    new Uri(path, UriKind.Absolute));
            }
        }
        catch
        {
            // icono opcional
        }
    }

    public void ApplyStartupFolder(string folder)
    {
        if (DataContext is MainViewModel vm)
            vm.ScanVM.SelectFolder(folder);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Metadata queries run off the UI thread and do not start a file scan.
        _ = ViewModel.ScanVM.RefreshDrivesCommand.ExecuteAsync(null);
        _tray = new TrayController(
            this,
            shouldCloseToTray: () => ViewModel.SettingsVM.CloseToTray,
            onScan: () =>
            {
                ShowFromTray();
                if (ViewModel.ScanVM.ScanCommand.CanExecute(null))
                    ViewModel.ScanVM.ScanCommand.Execute(null);
            },
            onOrganize: () =>
            {
                ShowFromTray();
                if (ViewModel.ActionVM.OrganizeFolderCommand.CanExecute(null))
                {
                    ViewModel.ActionVM.OrganizeFolderCommand.Execute(null);
                }
                else if (ViewModel.ScanVM.ScanCommand.CanExecute(null))
                {
                    ViewModel.StatusText =
                        "Escaneando para organizar… al terminar, Organizar (Ctrl+O) o el menú de bandeja.";
                    ViewModel.ScanVM.ScanCommand.Execute(null);
                }
            },
            onRules: () =>
            {
                ShowFromTray();
                if (ViewModel.OpenRulesCommand.CanExecute(null))
                    ViewModel.OpenRulesCommand.Execute(null);
            });

        ViewModel.AttachTrayTooltip(text => _tray?.Tray.SetTooltip(text));
        ViewModel.AttachProbeBalloon((title, text) =>
            _tray?.Tray.ShowBalloon(title, text, ToolTipIcon.Info, 4500));

        _probeScheduler = new BackgroundProbeScheduler(
            () => ViewModel.SettingsSnapshot(),
            result => Dispatcher.Invoke(() => ViewModel.OnBackgroundProbeResult(result)));

        if (ViewModel.SettingsVM.BackgroundProbeEnabled)
            _probeScheduler.Start();

        ViewModel.ProbeRequested += async () =>
        {
            if (_probeScheduler is not null)
                await _probeScheduler.ProbeOnceAsync();
        };

        await ViewModel.CheckWeeklyReminderAsync((title, text) =>
            _tray?.Tray.ShowBalloon(title, text));

        if (!string.IsNullOrWhiteSpace(App.LaunchArgs.ScanFolder))
        {
            ShowFromTray();
            if (ViewModel.ScanVM.ScanCommand.CanExecute(null))
                ViewModel.ScanVM.ScanCommand.Execute(null);
        }
        else if (!ViewModel.HasScanResults)
        {
            if (ViewModel.SelectDownloadsAndScanCommand.CanExecute(null))
                ViewModel.SelectDownloadsAndScanCommand.Execute(null);
        }
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        ViewModel.PersistSettings();
        _probeScheduler?.Dispose();
        _probeScheduler = null;
        _tray?.Dispose();
        _tray = null;
    }
}
