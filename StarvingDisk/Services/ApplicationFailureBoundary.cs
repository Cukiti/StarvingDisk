using Application = System.Windows.Application;
using System.Windows.Threading;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ApplicationFailureBoundary : IDisposable
{
    private readonly Application _app;
    private readonly FatalFailureHandler _handler;
    public ApplicationFailureBoundary(Application app, FatalFailureHandler handler)
    {
        _app = app; _handler = handler;
        _app.DispatcherUnhandledException += DispatcherFailed;
        System.Windows.Forms.Application.ThreadException += FormsFailed;
        AppDomain.CurrentDomain.UnhandledException += BackgroundFailed;
    }
    private void DispatcherFailed(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        // Replace WPF's default notice; the production termination callback never returns.
        args.Handled = true;
        _handler.Handle(args.Exception, FailureOrigin.Dispatcher);
    }
    private void BackgroundFailed(object sender, UnhandledExceptionEventArgs args) =>
        _handler.Handle(args.ExceptionObject as Exception ?? new InvalidOperationException(), FailureOrigin.Background);
    private void FormsFailed(object sender, ThreadExceptionEventArgs args) => _handler.Handle(args.Exception, FailureOrigin.WindowsForms);
    public void Dispose()
    {
        _app.DispatcherUnhandledException -= DispatcherFailed;
        System.Windows.Forms.Application.ThreadException -= FormsFailed;
        AppDomain.CurrentDomain.UnhandledException -= BackgroundFailed;
    }
}
