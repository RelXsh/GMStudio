using System;
using Avalonia;
using GMStudio.Models;

namespace GMStudio.Controls;

internal enum CounterAction { Minus, Plus, Reset, Edit, Value }

internal static class CounterLayout
{
    internal static readonly CounterAction[] Actions = Enum.GetValues<CounterAction>();

    internal static Rect ActionBounds(Rect bounds, double scale, CounterAction action, CounterDisplayMode mode)
    {
        if (action == CounterAction.Value)
        {
            double top = mode == CounterDisplayMode.Numerical ? bounds.Y + 38 * scale : bounds.Bottom - 69 * scale;
            return new Rect(bounds.X + 12 * scale, top, bounds.Width - 24 * scale, bounds.Bottom - 46 * scale - top);
        }

        double width = (bounds.Width - 38 * scale) / 4;
        return new Rect(bounds.X + (10 + 6 * (int)action) * scale + (int)action * width,
            bounds.Bottom - 37 * scale, width, 27 * scale);
    }

    internal static Rect GraphicBounds(Rect bounds, double scale) =>
        new(bounds.X + 14 * scale, bounds.Y + 36 * scale, bounds.Width - 28 * scale, bounds.Height - 109 * scale);
}
