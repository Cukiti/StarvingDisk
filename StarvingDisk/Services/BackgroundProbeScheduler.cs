using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>
/// Temporizador de sondeo en segundo plano (no bloquea UI).
/// </summary>
public sealed class BackgroundProbeScheduler : IDisposable
{
    private readonly BackgroundProbeService _probe = new();
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<ProbeResult> _onResult;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _disposed;

    public BackgroundProbeScheduler(Func<AppSettings> getSettings, Action<ProbeResult> onResult)
    {
        _getSettings = getSettings;
        _onResult = onResult;
    }

    public void Start()
    {
        Stop();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // ignore
        }

        _cts?.Dispose();
        _cts = null;
        _loop = null;
    }

    public async Task ProbeOnceAsync()
    {
        var settings = _getSettings();
        if (!settings.BackgroundProbeEnabled)
            return;

        var folder = settings.WatchFolder;
        if (string.IsNullOrWhiteSpace(folder))
            folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var result = await _probe.ProbeAsync(folder, settings, cts.Token)
            .ConfigureAwait(false);
        if (result is not null)
            _onResult(result);
    }

    private async Task LoopAsync(CancellationToken token)
    {
        // Primera pasada tras un pequeño delay (arranque)
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                var settings = _getSettings();
                if (settings.BackgroundProbeEnabled)
                {
                    await ProbeOnceAsync().ConfigureAwait(false);
                    var hours = Math.Clamp(settings.BackgroundProbeIntervalHours, 1, 168);
                    await Task.Delay(TimeSpan.FromHours(hours), token).ConfigureAwait(false);
                }
                else
                {
                    await Task.Delay(TimeSpan.FromMinutes(15), token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(30), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
