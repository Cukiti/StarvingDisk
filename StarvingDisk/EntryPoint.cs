using StarvingDisk.Services;

namespace StarvingDisk;

public static class EntryPoint
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Worker mode must never construct Application, services, a window or Windows integrations.
        if (args.Contains("--preview-worker", StringComparer.Ordinal))
            return args.Length == 1 ? PreviewWorkerHost.Run() : 2;
        var failure = new FatalFailureHandler((error, origin) =>
            new LocalFailureStore(System.IO.Path.Combine(AppDataPaths.DirectoryPath, "diagnostics")).TryCapture(error, origin),
            message => System.Windows.MessageBox.Show(message, "StarvingDisk — cierre por error",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error), Environment.Exit,
            ApplicationWorkGate.Process.Halt);
        try
        {
            var app = new App();
            using var boundary = new ApplicationFailureBoundary(app, failure);
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception error)
        {
            failure.Handle(error, Models.FailureOrigin.Startup);
            return 1;
        }
    }
}
