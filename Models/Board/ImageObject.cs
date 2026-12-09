using System;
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

    internal ImageObject(byte[] data)
    {
        _image = new BoardImage(data);
        double scale = Math.Min(1, 420.0 / Math.Max(Bitmap.PixelSize.Width, Bitmap.PixelSize.Height));
        Size = new Size(Bitmap.PixelSize.Width * scale, Bitmap.PixelSize.Height * scale);
    }
}
