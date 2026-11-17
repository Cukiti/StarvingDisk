namespace StarvingDisk.Models;

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.System;

    public bool AnimationsEnabled { get; set; } = true;

    public bool MinimizeToTray { get; set; } = true;

    public bool CloseToTray { get; set; } = true;

    public bool WeeklyReminderEnabled { get; set; } = true;

    public DateTime? LastReminderUtc { get; set; }

    public string? WatchFolder { get; set; }

    public List<CustomRule> Rules { get; set; } = [];

    /// <summary>No tocar archivos modificados en los últimos N días (0 = desactivado).</summary>
    public int ProtectRecentDays { get; set; } = 3;

    /// <summary>
    /// Patrones glob de lista blanca (nunca sugerir acción automática).
    /// Ej: *.pem, *wallet*, *.key
    /// </summary>
    public List<string> WhitelistPatterns { get; set; } =
    [
        "*.pem",
        "*.key",
        "*.p12",
        "*.pfx",
        "*wallet*",
        "*password*",
        "*secreto*",
        "*secret*"
    ];

    /// <summary>Tras escanear, mostrar resumen (true) o lista avanzada (false).</summary>
    public bool PreferSummaryView { get; set; } = true;

    /// <summary>Marcar instaladores si el programa ya está en Windows.</summary>
    public bool DetectInstalledSoftware { get; set; } = true;

    /// <summary>Detectar copias que ya existen en Documentos/Imágenes/etc.</summary>
    public bool DetectCrossFolderDuplicates { get; set; } = true;

    /// <summary>OCR local en capturas/imágenes para facturas y similares.</summary>
    public bool EnableOcrHints { get; set; } = true;

    /// <summary>Sondeo ligero en segundo plano para tooltip de bandeja.</summary>
    public bool BackgroundProbeEnabled { get; set; } = true;

    /// <summary>Intervalo del sondeo en horas (1–168).</summary>
    public int BackgroundProbeIntervalHours { get; set; } = 12;

    /// <summary>Última estimación liberable del sondeo (bytes).</summary>
    public long LastProbeLiberableBytes { get; set; }

    public int LastProbeFileCount { get; set; }

    public DateTime? LastProbeUtc { get; set; }

    /// <summary>Menú contextual del Explorador registrado.</summary>
    public bool ExplorerContextMenuEnabled { get; set; }

    /// <summary>Iniciar con Windows (minimizado a bandeja).</summary>
    public bool StartWithWindows { get; set; }
}
