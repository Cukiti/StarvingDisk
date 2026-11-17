using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using StarvingDisk.Models;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace StarvingDisk.Services;

/// <summary>Two palettes; System is a preference that follows Windows, not a third palette.</summary>
public sealed class ThemeService : IDisposable
{
    private AppTheme _preference;
    private bool _disposed;

    public ThemeService() => SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

    public static AppTheme Resolve(AppTheme preference, bool systemIsLight) => preference switch
    {
        AppTheme.Light => AppTheme.Light,
        AppTheme.Dark => AppTheme.Dark,
        _ => systemIsLight ? AppTheme.Light : AppTheme.Dark
    };

    public void Apply(AppTheme preference)
    {
        if (_disposed) return;
        _preference = preference;
        var light = Resolve(preference, ReadSystemIsLight()) == AppTheme.Light;
        var values = light
            ? new[] { "#F3F5F9", "#FFFFFF", "#E9EEF5", "#D2DAE7", "#17243C", "#52627A", "#086A9E", "#2563EB", "#087B53", "#B72C45", "#E0ECFB", "#956000", "#FFFFFF" }
            : new[] { "#0C111B", "#131C2A", "#1B283C", "#2C3D56", "#F0F5FC", "#A4B4CB", "#67D3EF", "#2563EB", "#6EE7B4", "#FF96A8", "#203B55", "#FFDC87", "#FFFFFF" };
        var names = new[] { "Bg", "Surface", "SurfaceAlt", "Border", "Text", "Muted", "Accent", "AccentDark", "Success", "Danger", "Hover", "Warning", "OnAccent" };
        var resources = Application.Current.Resources;
        for (var i = 0; i < names.Length; i++)
        {
            var color = (Color)ColorConverter.ConvertFromString(values[i]);
            resources[names[i] + "Color"] = color;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources[names[i] + "Brush"] = brush;
            if (names[i] == "Border") resources["BorderBrushKey"] = brush;
        }
        resources["IsLightTheme"] = light;
    }

    private static bool ReadSystemIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (System.Security.SecurityException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
        catch (System.IO.IOException) { return true; }
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed || _preference != AppTheme.System) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() => { if (!_disposed) Apply(_preference); });
    }

    public void Dispose()
    {
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
    }
}
