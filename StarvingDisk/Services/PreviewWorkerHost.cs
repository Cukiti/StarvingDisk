using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

internal static class PreviewWorkerHost
{
    internal const int RequestMagic = 0x53504451, ResponseMagic = 0x53504452, ReadyMagic = 0x53504453, Version = 2;
    internal const int MaxInputBytes = 16 * 1024 * 1024, MaxEdge = 1024;

    internal static int Run()
    {
        SetErrorMode(0x0001 | 0x0002 | 0x8000); // No native fault/open-file dialogs in this headless worker.
        try
        {
            using (var self = System.Diagnostics.Process.GetCurrentProcess())
                if (!PreviewWorkerSecurity.ReadContainer(self.Handle).IsAppContainer) return 2;
            PreviewWorkerSecurity.ApplyToCurrentProcess();
            using var output = Console.OpenStandardOutput();
            using var writer = new BinaryWriter(output);
            writer.Write(ReadyMagic); writer.Write(Version); writer.Flush();
            using var input = Console.OpenStandardInput();
            using var reader = new BinaryReader(input);
            if (reader.ReadInt32() != RequestMagic || reader.ReadInt32() != Version) return 2;
            var format = reader.ReadInt32();
            var edge = reader.ReadInt32();
            var width = reader.ReadInt32();
            var height = reader.ReadInt32();
            var length = reader.ReadInt32();
            if (format is not (1 or 2) || edge is < 1 or > MaxEdge || length is < 1 or > MaxInputBytes ||
                width is < 1 or > 16384 || height is < 1 or > 16384 || (long)width * height > 32_000_000) return 2;
            var bytes = new byte[length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) return 2;
            var prepared = PreviewImageInput.Prepare(bytes, format == 1 ? ".png" : ".jpg", new FilePreviewOptions
            { MaxImageBytes = MaxInputBytes, MaxImagePixels = 32_000_000, MaxImageDimension = 16384 }, CancellationToken.None);
            if (prepared.Width != width || prepared.Height != height) return 2;
            using var stream = new MemoryStream(prepared.Bytes, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width >= height) image.DecodePixelWidth = Math.Min(width, edge);
            else image.DecodePixelHeight = Math.Min(height, edge);
            image.StreamSource = stream;
            image.EndInit();
            if (image.PixelWidth < 1 || image.PixelHeight < 1 || image.PixelWidth > edge || image.PixelHeight > edge) return 2;
            var converted = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            var stride = checked(converted.PixelWidth * 4);
            var pixels = new byte[checked(stride * converted.PixelHeight)];
            converted.CopyPixels(pixels, stride, 0);
            writer.Write(ResponseMagic); writer.Write(Version);
            writer.Write(converted.PixelWidth); writer.Write(converted.PixelHeight); writer.Write(pixels.Length);
            writer.Write(pixels);
            writer.Flush();
            return 0;
        }
        catch (Exception) { return 2; } // Return no private paths or unbounded exception text over the pipe.
    }
    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
