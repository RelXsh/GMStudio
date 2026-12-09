using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace GMStudio.Models;

internal sealed class BoardImage
{
    internal const int MaximumBytes = 20 * 1024 * 1024;
    internal byte[] Data { get; }
    internal Bitmap Bitmap { get; }

    internal BoardImage(byte[] data)
    {
        ValidateSize(data.Length);
        using var encoded = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(encoded);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
            throw new InvalidDataException("Choose a valid PNG or JPEG image.");

        var info = codec.Info;
        if (info.Width < 1 || info.Height < 1 || (long)info.Width * info.Height > 32_000_000)
            throw new InvalidDataException("Images must contain at most 32 megapixels.");

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            Bitmap = new Bitmap(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            throw new InvalidDataException("The image could not be decoded.", ex);
        }

        Data = data;
    }

    internal static async Task<byte[]> ReadAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(chunk)) != 0)
        {
            ValidateSize(buffer.Length + count);
            buffer.Write(chunk, 0, count);
        }

        ValidateSize(buffer.Length);
        return buffer.ToArray();
    }

    private static void ValidateSize(long length)
    {
        if (length is <= 0 or > MaximumBytes)
            throw new InvalidDataException("Choose a non-empty image no larger than 20 MiB.");
    }
}
