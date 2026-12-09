using System;
using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed record StageStyle(string Title, uint Color, int? Hotkey);

internal sealed class StageObject : BoardObject
{
    internal const double MinimumWidth = 140;
    internal const double MinimumHeight = 75;
    internal static readonly StageStyle DefaultStyle = new("Stage", 0xFF6587CC, null);

    internal StageObject()
    {
        Size = new Size(540, 340);
    }

    internal StageStyle Style { get; set; } = DefaultStyle;
    internal Rect HeaderBounds => new(Bounds.Position, new Size(Size.Width, Math.Min(34, Size.Height)));

    internal bool HitBorderOrHeader(Point point, double tolerance)
    {
        if (HeaderBounds.Contains(point))
            return true;

        var bounds = Bounds;
        if (!bounds.Inflate(tolerance).Contains(point))
            return false;

        return Math.Abs(point.X - bounds.Left) <= tolerance || Math.Abs(point.X - bounds.Right) <= tolerance
            || Math.Abs(point.Y - bounds.Top) <= tolerance || Math.Abs(point.Y - bounds.Bottom) <= tolerance;
    }
}
