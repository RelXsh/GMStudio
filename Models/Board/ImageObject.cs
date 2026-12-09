using System;
using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed class ImageObject : BoardObject
{
    private readonly BoardImage _image;

    internal byte[] Data => _image.Data;
    internal Bitmap Bitmap => _image.Bitmap;
    internal bool IsLocked { get; set; }
    internal ImageCrop? Crop { get; private set; }
    internal ImageCrop VisiblePixels => Crop ?? ImageCrop.Full(Bitmap.PixelSize);

    internal ImageObject(byte[] data, ImageCrop? crop = null)
    {
        _image = new BoardImage(data);
        if (crop != null && !crop.Fits(Bitmap.PixelSize))
        {
            Bitmap.Dispose();
            throw new InvalidDataException("An image crop extends outside the original image.");
        }

        var pixels = crop ?? ImageCrop.Full(Bitmap.PixelSize);
        double scale = Math.Min(1, 420.0 / Math.Max(pixels.Width, pixels.Height));
        SetCrop(crop, new Size(pixels.Width * scale, pixels.Height * scale));
    }

    internal void SetCrop(ImageCrop? crop, Size size)
    {
        Crop = crop == ImageCrop.Full(Bitmap.PixelSize) ? null : crop;
        Size = size;
    }
}
