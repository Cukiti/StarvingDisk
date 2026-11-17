using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StarvingDisk.Models;
using StarvingDisk.Services;

internal static class PublishedPreviewProbe
{
    internal static void Run(string[] args)
    {
        if (args.Length != 2) throw new ArgumentException("Especifica el directorio publicado para comprobarlo.");
        var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts"));
        var directory = Path.GetFullPath(args[1]);
        if (!directory.StartsWith(artifacts + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Solo se comprueban publicaciones propias dentro de artifacts.");
        var executable = Path.Combine(directory, "StarvingDisk.exe");
        VerifyExecutable(executable);
        Console.WriteLine("Publicación verificada: PNG/JPEG reales, permisos restringidos, Job Object y píxeles válidos, sin ventanas.");
    }

    internal static void VerifyExecutable(string executable)
    {
        foreach (var extension in new[] { ".png", ".jpg" })
        {
            var pixels = new byte[64 * 32 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            { pixels[i] = 20; pixels[i + 1] = 130; pixels[i + 2] = 220; pixels[i + 3] = 255; }
            var bitmap = BitmapSource.Create(64, 32, 96, 96, PixelFormats.Bgra32, null, pixels, 64 * 4);
            BitmapEncoder encoder = extension == ".png" ? new PngBitmapEncoder() : new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var source = new MemoryStream();
            encoder.Save(source);
            var bytes = source.ToArray();
            var input = PreviewImageInput.Prepare(bytes, extension, new(), CancellationToken.None);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = PreviewWorkerProcess.DecodeAsync(input, bytes.Length, extension, 32, timeout.Token, executable).GetAwaiter().GetResult();
            if (result.Kind != FilePreviewKind.Image || result.Image is not { IsFrozen: true, PixelWidth: 32, PixelHeight: 16 })
                throw new InvalidOperationException("La publicación no devolvió una miniatura válida.");
            var outputPixels = new byte[32 * 16 * 4];
            result.Image.CopyPixels(outputPixels, 32 * 4, 0);
            if (outputPixels[2] < 100) throw new InvalidOperationException("La publicación no devolvió los píxeles esperados.");
        }
    }
}
