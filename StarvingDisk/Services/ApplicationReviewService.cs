using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace StarvingDisk.Services;

public sealed record ApplicationReviewItem(string Registration, string Name, string Version, string Publisher,
    string? PackageFamily, bool ObservedRunning)
{
    public string Kind => PackageFamily is null ? "Programa de escritorio" : "Aplicación empaquetada";
    public DateTimeOffset? LastObserved { get; init; }
    public string Observation => ObservedRunning ? "Proceso asociado detectado al actualizar"
        : LastObserved is { } seen ? $"Última detección local · {seen.ToLocalTime():g}" : "Uso sin verificar";
    public string ObservationTime => ObservedRunning && LastObserved is { } seen
        ? $"Última detección guardada · {seen.ToLocalTime():g}" : "";
}

internal sealed record ApplicationReviewInventory(IReadOnlyList<ApplicationReviewItem> Items, bool Partial);

internal static class ApplicationReviewService
{
    internal const string InstalledSettingsUri = "ms-settings:appsfeatures";
    internal static string PackageSettingsUri(string family) => "ms-settings:appsfeatures-app?" + Uri.EscapeDataString(family);

    internal static ApplicationReviewInventory Read()
    {
        var (desktop, partial) = InstalledSoftwareService.ReadDesktopApps(visibleOnly: true);
        var processes = CurrentProcessPaths();
        var entries = new List<ApplicationReviewItem>(desktop.Count);
        foreach (var item in desktop)
        {
            var executable = RegisteredExecutable(item.RegisteredIcon);
            entries.Add(new(item.Registration!, item.DisplayName, item.DisplayVersion?.Trim() ?? "", item.Publisher ?? "", null,
                executable is not null && processes.Contains(executable)));
        }

        try
        {
            foreach (var package in new PackageManager().FindPackagesForUserWithPackageTypes("", PackageTypes.Main))
            {
                try
                {
                    if (package.IsFramework || package.IsResourcePackage || package.IsBundle || package.SignatureKind == PackageSignatureKind.System)
                        continue;
                    var name = package.DisplayName?.Trim();
                    if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) continue;
                    var family = package.Id.FamilyName;
                    if (string.IsNullOrWhiteSpace(family)) continue;
                    var version = package.Id.Version;
                    var directory = LocalFullPath(package.InstalledPath);
                    var prefix = directory is null ? null : Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar;
                    entries.Add(new(family, name, $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}",
                        package.PublisherDisplayName ?? "", family,
                        prefix is not null && processes.Any(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))));
                }
                catch (Exception ex) when (IsInventoryError(ex)) { partial = true; }
            }
        }
        catch (Exception ex) when (IsInventoryError(ex)) { partial = true; }

        var sorted = entries.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Registration, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(sorted, partial);
    }

    private static bool IsInventoryError(Exception error) => error is COMException or UnauthorizedAccessException or IOException
        or InvalidOperationException or System.Security.SecurityException;

    private static HashSet<string> CurrentProcessPaths()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var current = Process.GetCurrentProcess();
        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch (Win32Exception) { return paths; }
        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == current.SessionId && LocalFullPath(process.MainModule?.FileName) is { } path)
                        paths.Add(path);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        return paths;
    }

    internal static string? RegisteredExecutable(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return null;
        var value = Environment.ExpandEnvironmentVariables(icon.Trim());
        var comma = value.LastIndexOf(',');
        if (comma >= 0 && int.TryParse(value.AsSpan(comma + 1), out _)) value = value[..comma].TrimEnd();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
        if (value.Contains('"') || !string.Equals(Path.GetExtension(value), ".exe", StringComparison.OrdinalIgnoreCase)) return null;
        return LocalFullPath(value);
    }

    private static string? LocalFullPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value) ||
            value.StartsWith(@"\\", StringComparison.Ordinal) || value.IndexOf(':', 2) >= 0) return null;
        try { return Path.GetFullPath(value); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }
}
