using System;
using Avalonia;
using Avalonia.Media.Imaging;

namespace GMStudio.Models;

internal sealed record ImageCrop(int X, int Y, int Width, int Height)
{
    internal static ImageCrop Full(PixelSize image) => new(0, 0, image.Width, image.Height);

    internal bool Fits(PixelSize image) =>
        X >= 0 && Y >= 0 && Width > 0 && Height > 0
        && X <= image.Width - Width && Y <= image.Height - Height;

    internal Rect MapTo(Rect area, PixelSize image)
    {
        double scaleX = area.Width / image.Width;
        double scaleY = area.Height / image.Height;
        return new Rect(area.X + X * scaleX, area.Y + Y * scaleY, Width * scaleX, Height * scaleY);
    }

    internal Rect SourceBounds(Bitmap bitmap) => MapTo(new Rect(bitmap.Size), bitmap.PixelSize);

    internal static ImageCrop FromDrag(Point start, Point end, Rect shown, PixelSize image)
    {
        double PixelX(double x) => Math.Clamp((x - shown.X) / shown.Width, 0, 1) * image.Width;
        double PixelY(double y) => Math.Clamp((y - shown.Y) / shown.Height, 0, 1) * image.Height;
        int left = Math.Clamp((int)Math.Floor(PixelX(Math.Min(start.X, end.X))), 0, image.Width - 1);
        int top = Math.Clamp((int)Math.Floor(PixelY(Math.Min(start.Y, end.Y))), 0, image.Height - 1);
        int right = Math.Clamp((int)Math.Ceiling(PixelX(Math.Max(start.X, end.X))), left + 1, image.Width);
        int bottom = Math.Clamp((int)Math.Ceiling(PixelY(Math.Max(start.Y, end.Y))), top + 1, image.Height);
        return new ImageCrop(left, top, right - left, bottom - top);
    }
}
