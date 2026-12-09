using Avalonia;

namespace GMStudio.Controls;

internal static class EnemyStatBlockLayout
{
    internal static Rect EditBounds(Rect bounds, double scale) =>
        new(bounds.Right - 66 * scale, bounds.Y + 10 * scale, 56 * scale, 26 * scale);
}
