using System.Windows;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.DependencyInjection;
using MessageBox = System.Windows.MessageBox;

namespace StarvingDisk;

public partial class App : System.Windows.Application
{
    public static StartupArgs LaunchArgs { get; private set; } = new();

    public App() : this(null) { }

    private readonly bool _initializeRuntime;

    public App(IServiceProvider? services, bool initializeRuntime = true)
    {
        _initializeRuntime = initializeRuntime;
        Ioc.Default.ConfigureServices(
            services ?? new ServiceCollection()
                .AddSingleton<FileScanService>()
                .AddSingleton<ClassificationService>()
                .AddSingleton<DuplicateDetectionService>()
                .AddSingleton<CrossFolderDuplicateService>()
                .AddSingleton<InstalledSoftwareService>()
                .AddSingleton<LocalOcrService>()
                .AddSingleton<ProtectionService>()
                .AddSingleton<ImpactPreviewService>()
                .AddSingleton<FileActionService>()
                .AddSingleton<DocumentOrganizerService>()
                .AddSingleton<SettingsStore>()
                .AddSingleton<FilePreferenceStore>()
                .AddSingleton<ProjectStore>()
                .AddSingleton<HistoryStore>()
                .AddSingleton<ReminderService>()
                .AddTransient<SettingsViewModel>()
                .AddTransient<ScanViewModel>()
                .AddTransient<ActionViewModel>()
                .AddTransient<MainViewModel>()
                .BuildServiceProvider()
        );
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!_initializeRuntime) return;
        _ = PreviewContainerRecovery.Startup; // Bounded recovery in the background; never replay file operations.
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

        LaunchArgs = StartupArgs.Parse(e.Args);

        try
        {
            if (LaunchArgs.RegisterContextMenu)
            {
                ExplorerContextMenuService.Register();
                if (!LaunchArgs.Quiet)
                {
                    MessageBox.Show(
                        "Listo. El menú del Explorador ya está activo.\n\n" +
                        "Clic derecho en cualquier carpeta → «Organizar con StarvingDisk».\n" +
                        "Se escanea al abrir · organiza con vista previa · deshacer con Ctrl+Z · 100% local.",
                        "StarvingDisk",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                if (string.IsNullOrWhiteSpace(LaunchArgs.ScanFolder) && !LaunchArgs.StartMinimized)
                {
                    // Solo registro: no abrir UI si se pidió quiet o solo register
                    if (LaunchArgs.Quiet)
                    {
                        Shutdown();
                        return;
                    }
                }
            }

            if (LaunchArgs.UnregisterContextMenu)
            {
                ExplorerContextMenuService.Unregister();
                if (!LaunchArgs.Quiet)
                {
                    MessageBox.Show(
                        "Menú contextual desactivado.\n\n" +
                        "Puedes volver a activarlo en la app (panel Confianza → Menú del Explorador).",
                        "StarvingDisk",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                if (LaunchArgs.Quiet && string.IsNullOrWhiteSpace(LaunchArgs.ScanFolder))
                {
                    Shutdown();
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            if (!LaunchArgs.Quiet)
            {
                MessageBox.Show(
                    $"No se pudo actualizar el menú contextual:\n{ex.Message}\n\n" +
                    "Puedes reintentarlo en la app (panel Confianza → Menú del Explorador).\n" +
                    "Organizar en la app sigue disponible · 100% local.",
                    "StarvingDisk",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        // Actualizar rutas solo para integraciones que el usuario ya había activado.
        try
        {
            if (StartupWithWindowsService.IsEnabled()) StartupWithWindowsService.Enable();
            if (ExplorerContextMenuService.IsRegistered()) ExplorerContextMenuService.Register();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"No se pudo actualizar una integración existente: {ex.Message}");
        }

        var main = new MainWindow();
        MainWindow = main;

        if (!string.IsNullOrWhiteSpace(LaunchArgs.ScanFolder))
            main.ApplyStartupFolder(LaunchArgs.ScanFolder);

        if (LaunchArgs.StartMinimized)
        {
            main.WindowState = WindowState.Minimized;
            main.ShowInTaskbar = false;
            main.Show();
            main.Hide();
        }
        else
        {
            main.Show();
        }
    }
}
