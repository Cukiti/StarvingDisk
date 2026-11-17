using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace StarvingDisk.Services;

public sealed class InstalledAppInfo
{
    public required string DisplayName { get; init; }
    public string? DisplayVersion { get; init; }
    public required string NormalizedName { get; init; }
    internal string? Publisher { get; init; }
    internal string? RegisteredIcon { get; init; }
    internal string? Registration { get; init; }
}

/// <summary>
/// Lee programas instalados desde el registro de Windows (Uninstall).
/// </summary>
public sealed class InstalledSoftwareService
{
    private IReadOnlyList<InstalledAppInfo>? _cache;
    private static readonly Regex Noise = new(
        @"[\s_\-\.]+|setup|installer|install|update|x64|x86|win64|win32|offline|online|full|bundle|redistributable|runtime|v\d+(\.\d+)*|\d+(\.\d+){1,3}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public IReadOnlyList<InstalledAppInfo> GetInstalledApps(bool forceRefresh = false)
    {
        if (_cache is not null && !forceRefresh)
            return _cache;

        var (apps, _) = ReadDesktopApps(visibleOnly: false);

        _cache = apps
            .GroupBy(a => a.NormalizedName)
            .Select(g => g.First())
            .Where(a => a.NormalizedName.Length >= 3)
            .OrderByDescending(a => a.NormalizedName.Length)
            .ToList();

        return _cache;
    }

    internal static (IReadOnlyList<InstalledAppInfo> Apps, bool Partial) ReadDesktopApps(bool visibleOnly)
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var apps = new List<InstalledAppInfo>();
        var partial = false;
        Read(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);
        if (Environment.Is64BitOperatingSystem) Read(RegistryHive.LocalMachine, RegistryView.Registry32);
        Read(RegistryHive.CurrentUser, RegistryView.Default);
        return (apps, partial);

        void Read(RegistryHive hive, RegistryView view)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(uninstall);
                if (key is not null) partial |= ReadUninstallKey(key, apps, $"{hive}:{view}:", visibleOnly);
            }
            catch (Exception ex) when (IsRegistryReadError(ex)) { partial = true; }
        }
    }

    private static bool IsRegistryReadError(Exception error) => error is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static bool ReadUninstallKey(RegistryKey key, List<InstalledAppInfo> apps, string registrationPrefix, bool visibleOnly)
    {
        var partial = false;
        foreach (var subName in key.GetSubKeyNames())
        {
            try
            {
                using var sub = key.OpenSubKey(subName);
                if (sub is null) continue;

                var name = sub.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                if (visibleOnly && (sub.GetValue("SystemComponent") is 1 || sub.GetValue("ParentKeyName") is string { Length: > 0 }))
                    continue;

                // Ignorar actualizaciones de Windows / hotfixes ruidosos
                if (name.StartsWith("Update for", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Security Update", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))
                    continue;

                var version = sub.GetValue("DisplayVersion") as string;
                apps.Add(new InstalledAppInfo
                {
                    DisplayName = name.Trim(),
                    DisplayVersion = version,
                    NormalizedName = Normalize(name),
                    Publisher = visibleOnly ? (sub.GetValue("Publisher") as string)?.Trim() : null,
                    RegisteredIcon = visibleOnly ? sub.GetValue("DisplayIcon") as string : null,
                    Registration = registrationPrefix + subName
                });
            }
            catch (Exception ex) when (IsRegistryReadError(ex)) { partial = true; }
        }
        return partial;
    }

    public InstalledAppInfo? FindMatch(string fileName)
    {
        var apps = GetInstalledApps();
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var normalizedFile = Normalize(stem);
        if (normalizedFile.Length < 3)
            return null;

        // Match: nombre instalado contenido en el archivo o viceversa (con longitud mínima)
        InstalledAppInfo? best = null;
        var bestScore = 0;

        foreach (var app in apps)
        {
            if (app.NormalizedName.Length < 4)
                continue;

            if (normalizedFile.Contains(app.NormalizedName, StringComparison.Ordinal) ||
                app.NormalizedName.Contains(normalizedFile, StringComparison.Ordinal))
            {
                var score = Math.Min(app.NormalizedName.Length, normalizedFile.Length);
                // Penalizar matches demasiado genéricos
                if (score < 4) continue;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = app;
                }
            }
        }

        return best;
    }

    public void ApplyToInstallers(IList<Models.FileItem> files)
    {
        _ = GetInstalledApps(); // warm cache

        foreach (var file in files)
        {
            if (file.IsProtected || file.UserDecision != Models.FileDecision.None || file.MatchedRuleName is not null || file.DuplicateGroupId is not null)
                continue;

            var ext = file.Extension;
            if (ext is not (".exe" or ".msi" or ".msix" or ".appx"))
                continue;

            // Solo sugerir si parece instalador o ya está categorizado como tal
            var nameLower = file.Name.ToLowerInvariant();
            var looksInstaller =
                file.Category == Models.FileCategory.Installers ||
                nameLower.Contains("setup") ||
                nameLower.Contains("install") ||
                ext is ".msi" or ".msix" or ".appx";

            if (!looksInstaller)
                continue;

            var match = FindMatch(file.Name);
            if (match is null)
                continue;

            file.Category = Models.FileCategory.Installers;
            file.SuggestedAction = Models.SuggestedAction.Trash;
            file.IsSafeSuggestion = false;
            file.MatchedRuleName = null;
            file.Reason = match.DisplayVersion is { Length: > 0 } v
                ? $"Nombre parecido a {match.DisplayName} ({v}). Comprueba versión y si necesitas conservar el instalador"
                : $"Nombre parecido a {match.DisplayName}. Comprueba si necesitas conservar el instalador";
        }
    }

    public static string Normalize(string value)
    {
        var lower = value.ToLowerInvariant();
        var cleaned = Noise.Replace(lower, "");
        // Quitar no alfanuméricos residuales
        cleaned = Regex.Replace(cleaned, @"[^a-z0-9]", "");
        return cleaned;
    }
}
