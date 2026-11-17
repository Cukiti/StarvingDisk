namespace StarvingDisk.Services;

public sealed class ApplicationWorkGate
{
    public static ApplicationWorkGate Process { get; } = new();
    private int _halted;
    public bool IsHalted => Volatile.Read(ref _halted) != 0;
    public void Halt() => Interlocked.Exchange(ref _halted, 1);
    public void EnsureRunning()
    {
        if (IsHalted) throw new InvalidOperationException("La sesión ha fallado y debe cerrarse. No se iniciarán nuevos cambios de archivos.");
    }
}
