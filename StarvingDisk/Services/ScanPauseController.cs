namespace StarvingDisk.Services;

/// <summary>La espera ocurre en el trabajador de escaneo y admite cancelación.</summary>
public sealed class ScanPauseController : IDisposable
{
    private readonly ManualResetEventSlim _resumed = new(true);
    public bool IsPaused => !_resumed.IsSet;
    public void Pause() => _resumed.Reset();
    public void Resume() => _resumed.Set();
    public void Wait(CancellationToken token) => _resumed.Wait(token);
    public void Dispose() => _resumed.Dispose();
}
