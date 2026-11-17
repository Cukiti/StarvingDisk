using System.Drawing;
using System.Windows.Forms;
using Application = System.Windows.Application;
using Window = System.Windows.Window;
using WindowState = System.Windows.WindowState;

namespace StarvingDisk.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private bool _disposed;

    public event Action? ShowWindowRequested;
    public event Action? ScanRequested;
    public event Action? OrganizeRequested;
    public event Action? RulesRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _notifyIcon = new NotifyIcon
        {
            Text = "StarvingDisk · Organizar · 100% local",
            Icon = AppIcon.GetIcon(),
            Visible = true
        };

        var menu = new ContextMenuStrip();
        menu.RenderMode = ToolStripRenderMode.System;
        menu.Items.Add("Abrir StarvingDisk", null, (_, _) => ShowWindowRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Escanear ahora (Ctrl+E)", null, (_, _) => ScanRequested?.Invoke());
        menu.Items.Add("Organizar carpeta (Ctrl+O)…", null, (_, _) => OrganizeRequested?.Invoke());
        menu.Items.Add("Reglas opcionales…", null, (_, _) => RulesRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir de StarvingDisk", null, (_, _) => ExitRequested?.Invoke());
        _notifyIcon.ContextMenuStrip = menu;

        _notifyIcon.DoubleClick += (_, _) => ShowWindowRequested?.Invoke();
        _notifyIcon.BalloonTipClicked += (_, _) => ShowWindowRequested?.Invoke();
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info, int timeoutMs = 5000)
    {
        if (_disposed) return;
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = text;
        _notifyIcon.BalloonTipIcon = icon;
        _notifyIcon.ShowBalloonTip(timeoutMs);
    }

    public void SetTooltip(string text)
    {
        if (_disposed) return;
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}

/// <summary>Puente de ciclo de vida de la bandeja con la ventana principal.</summary>
public sealed class TrayController : IDisposable
{
    private readonly Window _window;
    private readonly TrayIconService _tray;
    private readonly Func<bool> _shouldCloseToTray;
    private readonly Action _onScan;
    private readonly Action _onOrganize;
    private readonly Action _onRules;
    private bool _exitRequested;

    public TrayController(
        Window window,
        Func<bool> shouldCloseToTray,
        Action onScan,
        Action onOrganize,
        Action onRules)
    {
        _window = window;
        _shouldCloseToTray = shouldCloseToTray;
        _onScan = onScan;
        _onOrganize = onOrganize;
        _onRules = onRules;
        _tray = new TrayIconService();

        _tray.ShowWindowRequested += ShowWindow;
        _tray.ScanRequested += () => Application.Current.Dispatcher.Invoke(_onScan);
        _tray.OrganizeRequested += () => Application.Current.Dispatcher.Invoke(_onOrganize);
        _tray.RulesRequested += () => Application.Current.Dispatcher.Invoke(_onRules);
        _tray.ExitRequested += ExitApp;

        _window.StateChanged += WindowOnStateChanged;
        _window.Closing += WindowOnClosing;
    }

    public TrayIconService Tray => _tray;

    private void WindowOnStateChanged(object? sender, EventArgs e)
    {
        if (_window.WindowState == WindowState.Minimized && _shouldCloseToTray())
        {
            _window.Hide();
            _tray.ShowBalloon(
                "StarvingDisk",
                "En bandeja · clic der. → Organizar · doble clic vuelve · 100% local.",
                ToolTipIcon.Info,
                2600);
        }
    }

    private void WindowOnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exitRequested || !_shouldCloseToTray())
            return;

        e.Cancel = true;
        _window.Hide();
        _tray.ShowBalloon(
            "StarvingDisk",
            "Sigue en bandeja · clic der. → Organizar o Salir · 100% local.",
            ToolTipIcon.Info,
            2600);
    }

    private void ShowWindow()
    {
        _window.ShowInTaskbar = true;
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void ExitApp()
    {
        _exitRequested = true;
        _tray.Dispose();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _window.StateChanged -= WindowOnStateChanged;
        _window.Closing -= WindowOnClosing;
        _tray.Dispose();
    }
}
