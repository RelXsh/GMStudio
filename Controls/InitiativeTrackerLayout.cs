using System;
using Avalonia;

namespace GMStudio.Controls;

internal enum TrackerAction
{
    Step,
    Sort,
    Clear,
    EditRoster
}

internal static class InitiativeTrackerLayout
{
    internal static readonly TrackerAction[] Actions = Enum.GetValues<TrackerAction>();
    internal static string GetLabel(TrackerAction action) => Labels[(int)action];

    private static readonly string[] Labels = ["Step", "Sort", "Null everything", "Edit roster"];

    internal static Rect GetActionBounds(Rect bounds, double scale, TrackerAction action)
    {
        double width = (bounds.Width - 38 * scale) / Labels.Length;
        return new Rect(bounds.X + 10 * scale + (int)action * (width + 6 * scale), bounds.Y + 34 * scale,
            width, 28 * scale);
    }
}
