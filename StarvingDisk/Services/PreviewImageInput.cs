using System.Buffers.Binary;
using System.IO;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public sealed record PreviewImageInput(byte[] Bytes, int Width, int Height)
{
    /// <summary>Validate container bounds and remove ancillary metadata before native decoding.</summary>
    public static PreviewImageInput Prepare(byte[] input, string extension, FilePreviewOptions limits, CancellationToken token)
        => extension == ".png" ? Png(input, limits, token) : Jpeg(input, limits, token);

    private static void CheckDimensions(long width, long height, FilePreviewOptions limits)
    {
        if (width < 1 || height < 1 || width > limits.MaxImageDimension || height > limits.MaxImageDimension ||
            width * height > limits.MaxImagePixels)
            throw new InvalidDataException("La imagen supera el límite de dimensiones o píxeles para vista previa.");
    }
    private static PreviewImageInput Png(byte[] input, FilePreviewOptions limits, CancellationToken token)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (input.Length < 33 || !input.AsSpan(0, 8).SequenceEqual(signature) ||
            BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(8, 4)) != 13 || !input.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("La cabecera PNG no es válida.");
        var width = BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(20, 4));
        CheckDimensions(width, height, limits);
        using var output = new MemoryStream(input.Length);
        output.Write(signature);
        var offset = 8;
        var chunks = 0;
        var hasData = false;
        while (offset + 12 <= input.Length)
        {
            token.ThrowIfCancellationRequested();
            if (++chunks > 4096) throw new InvalidDataException("La imagen contiene demasiados bloques.");
            var length = BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(offset, 4));
            if ((long)offset + 12 + length > input.Length) throw new InvalidDataException("El PNG está incompleto.");
            var type = input.AsSpan(offset + 4, 4);
            if (type.SequenceEqual("IHDR"u8) && offset != 8) throw new InvalidDataException("El PNG repite su cabecera.");
            var keep = type.SequenceEqual("IHDR"u8) || type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8) ||
                type.SequenceEqual("PLTE"u8) || type.SequenceEqual("tRNS"u8);
            if (type.SequenceEqual("PLTE"u8) && (length > 768 || length % 3 != 0) || type.SequenceEqual("tRNS"u8) && length > 256)
                throw new InvalidDataException("La paleta o transparencia no son válidas.");
            if (type.SequenceEqual("IDAT"u8)) hasData = true;
            if (type.SequenceEqual("IEND"u8))
            {
                if (length != 0 || offset + 12 != input.Length || !hasData) throw new InvalidDataException("El final PNG no es válido.");
                output.Write(input, offset, 12);
                return new(output.ToArray(), (int)width, (int)height);
            }
            // Critical unknown chunks are not silently reinterpreted; metadata/APNG ancillary chunks are omitted.
            if (!keep && (type[0] & 0x20) == 0) throw new InvalidDataException("El PNG utiliza un bloque crítico no admitido.");
            var count = checked((int)length + 12);
            if (keep) output.Write(input, offset, count);
            offset += count;
        }
        throw new InvalidDataException("El PNG no tiene un final completo.");
    }

    private static PreviewImageInput Jpeg(byte[] input, FilePreviewOptions limits, CancellationToken token)
    {
        if (input.Length < 4 || input[0] != 0xFF || input[1] != 0xD8)
            throw new InvalidDataException("La cabecera JPEG no es válida.");
        using var output = new MemoryStream(input.Length);
        output.Write(input, 0, 2);
        var offset = 2;
        int width = 0, height = 0, segments = 0;
        var hasScan = false;
        while (offset < input.Length)
        {
            token.ThrowIfCancellationRequested();
            if (++segments > 4096 || input[offset] != 0xFF) throw new InvalidDataException("La estructura JPEG no es válida.");
            var start = offset++;
            while (offset < input.Length && input[offset] == 0xFF) offset++;
            if (offset >= input.Length) break;
            var marker = input[offset++];
            if (marker == 0xD9)
            {
                if (offset != input.Length || width == 0 || !hasScan) throw new InvalidDataException("El final JPEG no es válido.");
                output.WriteByte(0xFF); output.WriteByte(marker);
                return new(output.ToArray(), width, height);
            }
            if (marker is 0 or 0xD8 or >= 0xD0 and <= 0xD7 || offset + 2 > input.Length)
                throw new InvalidDataException("El JPEG contiene un marcador inesperado.");
            var length = BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(offset, 2));
            if (length < 2 || offset + length > input.Length) throw new InvalidDataException("El JPEG está incompleto.");
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                if (marker is not (0xC0 or 0xC2) || width != 0 || length < 8 || input[offset + 2] != 8)
                    throw new InvalidDataException("Esta variante JPEG no está admitida.");
                height = BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(offset + 3, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(offset + 5, 2));
                if (input[offset + 7] is not (1 or 3)) throw new InvalidDataException("Solo se admiten JPEG en gris o RGB.");
                CheckDimensions(width, height, limits);
            }
            // Drop EXIF, ICC, comments and thumbnails; the native decoder only receives image/coding data.
            if (marker is not (>= 0xE0 and <= 0xEF) && marker != 0xFE) output.Write(input, start, offset + length - start);
            offset += length;
            if (marker != 0xDA) continue;
            hasScan = true;
            var entropyStart = offset;
            while (offset < input.Length)
            {
                if ((offset & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
                if (input[offset] != 0xFF) { offset++; continue; }
                var next = offset + 1;
                while (next < input.Length && input[next] == 0xFF) next++;
                if (next >= input.Length) break;
                if (input[next] == 0 || input[next] is >= 0xD0 and <= 0xD7) { offset = next + 1; continue; }
                break;
            }
            output.Write(input, entropyStart, offset - entropyStart);
        }
        throw new InvalidDataException("El JPEG no tiene un final completo.");
    }
}
