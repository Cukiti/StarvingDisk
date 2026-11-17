using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class FatalFailureHandler(Func<Exception, FailureOrigin, string?> capture,
    Action<string> notify, Action<int> terminate, Action? inhibitNewWork = null)
{
    private int _handling;
    public void Handle(Exception error, FailureOrigin origin)
    {
        if (Interlocked.CompareExchange(ref _handling, 1, 0) != 0) return;
        try
        {
            inhibitNewWork?.Invoke();
            string? path = null;
            try { path = capture(error, origin); } catch (Exception) { }
            var message = "StarvingDisk debe cerrarse por un error inesperado.\n" +
                "No se puede confirmar el resultado del trabajo en curso.\n\n" +
                "Reinicia la aplicación y revisa Historial → Recuperación.\n" +
                "No se repetirán operaciones automáticamente.\n\n" +
                (path is null ? "No se pudo guardar el diagnóstico local." : "Diagnóstico local: " + path);
            try { notify(message); } catch (Exception) { }
        }
        finally { terminate(1); }
    }
}
