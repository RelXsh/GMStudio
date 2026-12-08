using System;
using Avalonia;

namespace GMStudio.Models.Board;

public abstract class BoardObject
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Point Position { get; set; }
    public Size Size { get; set; } = new(200, 150);

    public Rect Bounds => new(Position, Size);
}