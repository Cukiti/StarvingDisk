using System.IO;
using Windows.Management.Deployment;

internal static class InstalledPreviewProbe
{
    internal static void Run(string[] args)
    {
        if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]))
            throw new ArgumentException("Se requiere el nombre completo del paquete instalado, no una ruta.");
        var manager = new PackageManager();
        var package = manager.FindPackageForUser(string.Empty, args[1])
            ?? throw new InvalidOperationException("El paquete no está registrado para el usuario actual.");
        if (package.Id.Name != "LimpiaDescargas.Desktop" || package.Id.Publisher != "CN=LimpiaDescargas-Dev" ||
            package.Id.FamilyName != "LimpiaDescargas.Desktop_fn8x50s92rzky" || package.Id.FullName != args[1] ||
            !package.Status.VerifyIsOK() || package.IsDevelopmentMode)
            throw new InvalidOperationException("La identidad, estado o tipo de instalación no corresponde al paquete de QA esperado.");
        var directory = Path.GetFullPath(package.InstalledLocation.Path);
        var windowsApps = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"));
        if (!string.Equals(Path.GetDirectoryName(directory), windowsApps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(directory), package.Id.FullName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La ubicación registrada no coincide con WindowsApps y el nombre completo del paquete.");
        PublishedPreviewProbe.VerifyExecutable(Path.Combine(directory, "StarvingDisk.exe"));
        Console.WriteLine("Instalación verificada para PNG/JPEG: código del paquete registrado, copia privada AppContainer, límites y píxeles válidos. Sin ventanas ni cambios en WindowsApps.");
    }
}
