using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

/// <summary>Minimal local metadata, no exception messages, stacks, paths, contents or uploads.</summary>
public sealed class LocalFailureStore(string directory)
{
    public const int MaxReports = 10, MaxReportBytes = 4096;
    private readonly string _directory = Path.GetFullPath(directory);
    private readonly bool _absolute = Path.IsPathFullyQualified(directory);
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    public string? TryCapture(Exception error, FailureOrigin origin)
    {
        try
        {
            if (!_absolute || _directory.StartsWith(@"\\", StringComparison.Ordinal) || _directory.IndexOf(':', 2) >= 0) return null;
            RejectLink(_directory);
            Directory.CreateDirectory(_directory);
            RejectLink(_directory);
            var lockPath = Path.Combine(_directory, "diagnostics.lock");
            RejectLink(lockPath);
            using var lease = AtomicJsonFile.AcquireLock(lockPath);
            // Unknown entries consume the same budget and are preserved. Never enumerate an unbounded directory.
            if (Directory.EnumerateFileSystemEntries(_directory).Take(MaxReports + 1).Count() >= MaxReports + 1) return null;
            var report = new LocalFailureReport(1, Guid.NewGuid(), DateTime.UtcNow, origin,
                error switch
                {
                    OperationCanceledException => FailureKind.Cancelled,
                    UnauthorizedAccessException => FailureKind.AccessDenied,
                    IOException => FailureKind.InputOutput,
                    InvalidOperationException => FailureKind.InvalidState,
                    _ => FailureKind.Unexpected
                }, error.HResult,
                typeof(LocalFailureStore).Assembly.GetName().Version?.ToString() ?? "unknown",
                Environment.Version.ToString());
            var path = Path.Combine(_directory, report.Id.ToString("N") + ".json");
            AtomicJsonFile.Write(path, report, Options, keepBackup: false, maxBytes: MaxReportBytes);
            return path;
        }
        catch (Exception) { return null; } // A failed diagnostic must never prevent terminating the failed session.
    }
    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("La ubicación del diagnóstico no admite enlaces.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
