using Avalonia;
using GMStudio.Models;

namespace GMStudio.Controls;

internal static class DiceTrayLayout
{
    internal const int MaximumRollCount = 4;
    internal static Rect DieBounds(Rect bounds, double scale, int index) =>
        ButtonBounds(bounds, scale, index, DiceTrayObject.Dice.Length, 32);

    internal static Rect RollBounds(Rect bounds, double scale, int count) =>
        ButtonBounds(bounds, scale, count - 1, MaximumRollCount, 68);

    private static Rect ButtonBounds(Rect bounds, double scale, int index, int columns, double offset)
    {
        const double padding = 10;
        const double gap = 4;
        double width = (bounds.Width - (2 * padding + (columns - 1) * gap) * scale) / columns;
        return new Rect(bounds.X + padding * scale + index * (width + gap * scale),
            bounds.Y + offset * scale, width, 27 * scale);
    }
}
