using System;
using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal enum CounterDisplayMode
{
    Numerical,
    ProgressBar,
    ProgressClock
}

internal sealed record CounterState(
    string Title, long Current, long Minimum, long Maximum, long Step, long ResetValue,
    uint Accent, CounterDisplayMode Mode, bool EnforceMinimum, bool EnforceMaximum,
    bool ShowMaximum, int? Segments)
{
    internal const int MaximumSegments = 60;

    internal static CounterState Default { get; } =
        new("Counter", 0, 0, 6, 1, 0, 0xFF62C3AD, CounterDisplayMode.Numerical, true, true, false, null);

    internal static CounterState ProgressClock { get; } = Default with
    {
        Title = "Segment progress clock", Mode = CounterDisplayMode.ProgressClock
    };

    internal bool IsValid() => !string.IsNullOrWhiteSpace(Title) && Minimum <= Maximum && Step > 0
        && Enum.IsDefined(Mode) && (Segments == null || Segments is >= 1 and <= MaximumSegments)
        && Current == Bound(Current) && ResetValue == Bound(ResetValue);

    internal long Bound(long value)
    {
        if (EnforceMinimum)
            value = Math.Max(value, Minimum);
        if (EnforceMaximum)
            value = Math.Min(value, Maximum);
        return value;
    }

    internal CounterState Change(bool increase)
    {
        Int128 next = (Int128)Current + (increase ? (Int128)Step : -(Int128)Step);
        return WithValue((long)Int128.Clamp(next, long.MinValue, long.MaxValue));
    }

    internal CounterState WithValue(long value) => this with { Current = Bound(value) };
    internal CounterState Reset() => WithValue(ResetValue);

    internal double Progress => Minimum == Maximum
        ? (Current >= Maximum ? 1 : 0)
        : Math.Clamp((double)((Int128)Current - Minimum) / (double)((Int128)Maximum - Minimum), 0, 1);

    internal int SegmentCount => Segments ?? (int)Int128.Clamp(
        ((Int128)Maximum - Minimum + Step - 1) / Step, 1, MaximumSegments);
}

internal sealed class CounterObject : BoardObject
{
    internal const double MinimumWidth = 250;
    internal const double MinimumHeight = 160;

    internal CounterObject() => Size = new Size(280, 190);

    internal CounterState State { get; set; } = CounterState.Default;
}
