using System.IO;

namespace StarvingDisk.Services;

public static class AppDataPaths
{
    public const string LegacyName = "LimpiaDescargas";
    public const string ProductName = "StarvingDisk";

    // Las instalaciones existentes siguen utilizando sus datos; no se renombran carpetas del usuario.
    public static string DirectoryPath => Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    public static string Resolve(string localDataRoot)
    {
        var legacy = Path.Combine(localDataRoot, LegacyName);
        return Directory.Exists(legacy) ? legacy : Path.Combine(localDataRoot, ProductName);
    }
}
