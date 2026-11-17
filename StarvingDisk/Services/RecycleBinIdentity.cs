using System.IO;

namespace StarvingDisk.Services;

public static class RecycleBinIdentity
{
    public static bool MatchesReceipt(string originalPath, string displayName, string? originalLocation,
        string? itemPath, string? receiptPath)
    {
        if (receiptPath is null) return Matches(originalPath, displayName, originalLocation);
        // A receipt identifies the actual recycled item; hidden extensions must not invalidate it.
        return string.Equals(itemPath, receiptPath, StringComparison.OrdinalIgnoreCase) &&
            Matches(originalPath, Path.GetFileName(originalPath), originalLocation);
    }

    public static bool Matches(string originalPath, string name, string? originalLocation)
    {
        if (!Path.IsPathFullyQualified(originalPath) || string.IsNullOrWhiteSpace(originalLocation) ||
            !Path.IsPathFullyQualified(originalLocation) ||
            !string.Equals(Path.GetFileName(originalPath), name, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var original = Path.GetFullPath(originalPath);
            var location = Path.TrimEndingDirectorySeparator(Path.GetFullPath(originalLocation.Trim()));
            return string.Equals(location, original, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(location, Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(original)!), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    public static void EnsureUniqueMatch(int count)
    {
        if (count != 1) throw new IOException("No se pudo identificar un único archivo con su ubicación original. Revisa la Papelera de Windows manualmente.");
    }
}
