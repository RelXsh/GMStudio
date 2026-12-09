using System;
using Avalonia;

namespace GMStudio.Core;

public class Camera2D
{
    internal const double MinimumZoom = 0.1;
    internal const double MaximumZoom = 5;
    public Point Position { get; set; } = new(0, 0);
    public double Zoom { get; private set; } = 1.0;
    public Size ViewportSize { get; set; }

    public Vector ViewportCenter =>
        new(ViewportSize.Width / 2, ViewportSize.Height / 2);

    public Point WorldToScreen(Point world)
    {
        return new Point(
            (world.X - Position.X) * Zoom + ViewportCenter.X,
            (world.Y - Position.Y) * Zoom + ViewportCenter.Y
        );
    }

    public Point ScreenToWorld(Point screen)
    {
        return new Point(
            (screen.X - ViewportCenter.X) / Zoom + Position.X,
            (screen.Y - ViewportCenter.Y) / Zoom + Position.Y
        );
    }

    internal void RestoreView(Point position, double zoom)
    {
        Position = position;
        Zoom = zoom;
    }

    internal (Point Position, double Zoom) GetFitView(Rect bounds, double padding)
    {
        double width = Math.Max(1, ViewportSize.Width - 2 * padding);
        double height = Math.Max(1, ViewportSize.Height - 2 * padding);
        return (bounds.Center, Math.Clamp(Math.Min(width / bounds.Width, height / bounds.Height),
            MinimumZoom, MaximumZoom));
    }

    public void Pan(Vector screenDelta)
    {
        Position -= screenDelta / Zoom;
    }

    public void ZoomAt(Point screenPoint, double factor)
    {
        Point before = ScreenToWorld(screenPoint);

        Zoom = Math.Clamp(Zoom * factor, MinimumZoom, MaximumZoom);

        Point after = ScreenToWorld(screenPoint);

        Position += before - after;
    }
}
