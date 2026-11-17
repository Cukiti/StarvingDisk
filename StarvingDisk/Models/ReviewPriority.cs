namespace StarvingDisk.Models;

/// <summary>Prioridad orientativa, no probabilidad estadística ni autorización para borrar.</summary>
public enum ReviewPriority
{
    Keep = 0,
    ProbablyImportant = 25,
    Uncertain = 50,
    ProbablyDisposable = 75,
    ConfirmedDisposable = 100
}
