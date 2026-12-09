using System;
using Avalonia;

namespace GMStudio.Models.Board;

public abstract class BoardObject
{
    internal const double MinimumLayoutScale = 0.1;
    internal const double MaximumLayoutScale = 10;

    public Guid Id { get; init; } = Guid.NewGuid();

    public Point Position { get; set; }
    public Size Size { get; set; } = new(200, 150);
    internal double LayoutScale { get; set; } = 1;

    public Rect Bounds => new(Position, Size);
}
