namespace StarvingDisk.Models;

public enum AppTheme { System, Light, Dark }

public sealed record ThemeOption(AppTheme Value, string Label);
