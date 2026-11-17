using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed class ReminderService
{
    private readonly SettingsStore _store;

    public ReminderService(SettingsStore store)
    {
        _store = store;
    }

    public bool ShouldRemind(AppSettings settings)
    {
        if (!settings.WeeklyReminderEnabled)
            return false;

        if (settings.LastReminderUtc is DateTime last &&
            DateTime.UtcNow - last < TimeSpan.FromDays(7))
            return false;

        return true;
    }

    public async Task<(int fileCount, long totalBytes)?> ProbeFolderAsync(string? folder, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return null;

        return await Task.Run(() =>
        {
            long bytes = 0;
            var count = 0;
            try
            {
                foreach (var path in Directory.EnumerateFiles(folder))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(path);
                        bytes += info.Length;
                        count++;
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }
            catch
            {
                return ((int, long)?)null;
            }

            return (count, bytes);
        }, ct).ConfigureAwait(false);
    }

    public void MarkReminded(AppSettings settings)
    {
        var reminded = DateTime.UtcNow;
        _store.Update(current => current.LastReminderUtc = reminded);
        settings.LastReminderUtc = reminded;
    }
}
