using System;
using Avalonia;
using Avalonia.Media;
using GMStudio.Models;
using static GMStudio.Controls.BoardRenderer;

namespace GMStudio.Controls;

internal static class CounterRenderer
{
    private static readonly IBrush Surface = new SolidColorBrush(Color.Parse("#252933"));
    private static readonly IBrush Control = new SolidColorBrush(Color.Parse("#39465B"));
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#414855"));

    internal static void Draw(DrawingContext context, CounterObject counter, Rect bounds, double scale)
    {
        var state = counter.State;
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(Surface, null, bounds);
        Color color = Color.FromUInt32(state.Accent);
        var accent = new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B));
        context.FillRectangle(accent, new Rect(bounds.X, bounds.Y, bounds.Width, 3 * scale));

        string? limit = state.Current == state.Maximum && state.Current == state.Minimum ? "At limit"
            : state.Current == state.Maximum ? "Max" : state.Current == state.Minimum ? "Min" : null;
        DrawWidgetText(context, state.Title, new Rect(bounds.X + 12 * scale, bounds.Y + 10 * scale,
            bounds.Width - (limit == null ? 24 : 70) * scale, 22 * scale), 15 * scale);
        if (limit != null)
            DrawWidgetText(context, limit, new Rect(bounds.Right - 57 * scale, bounds.Y + 11 * scale,
                44 * scale, 18 * scale), 11 * scale, TextAlignment.Right, accent);

        Rect graphic = CounterLayout.GraphicBounds(bounds, scale);
        if (state.Mode == CounterDisplayMode.ProgressBar)
        {
            double height = Math.Min(18 * scale, graphic.Height);
            var bar = new Rect(graphic.X, graphic.Center.Y - height / 2, graphic.Width, height);
            context.DrawRectangle(Track, null, bar, height / 2, height / 2);
            if (state.Progress > 0)
            {
                using var progressClip = context.PushClip(new Rect(bar.Position, new Size(bar.Width * state.Progress, height)));
                context.DrawRectangle(accent, null, bar, height / 2, height / 2);
            }
        }
        else if (state.Mode == CounterDisplayMode.ProgressClock)
        {
            DrawClock(context, graphic, state, accent, scale);
        }

        foreach (var action in CounterLayout.Actions)
        {
            Rect area = CounterLayout.ActionBounds(bounds, scale, action, state.Mode);
            context.DrawRectangle(Control, null, area, 4 * scale, 4 * scale);
            string label = action switch
            {
                CounterAction.Minus => "−",
                CounterAction.Plus => "+",
                CounterAction.Reset => "Reset",
                CounterAction.Edit => "Edit",
                _ => state.Mode != CounterDisplayMode.Numerical || state.ShowMaximum
                    ? $"{state.Current} / {state.Maximum}" : state.Current.ToString()
            };
            double size = action == CounterAction.Value && state.Mode == CounterDisplayMode.Numerical ? 30 : 13;
            double font = Math.Min(size * scale, (area.Width - 10 * scale) / (label.Length * 0.62));
            double textHeight = Math.Min(area.Height, font * 1.4);
            var text = new Rect(area.X + 4 * scale, area.Center.Y - textHeight / 2, area.Width - 8 * scale, textHeight);
            DrawWidgetText(context, label, text, font, TextAlignment.Center);
        }
    }

    private static void DrawClock(DrawingContext context, Rect bounds, CounterState state, IBrush accent, double scale)
    {
        double diameter = Math.Min(bounds.Width, bounds.Height);
        double thickness = Math.Min(10 * scale, diameter / 4);
        double radius = (diameter - thickness) / 2;
        int segmentCount = state.SegmentCount;
        double segment = 2 * Math.PI / segmentCount;
        double gap = Math.Min(0.13, segment * 0.28);
        double progress = state.Progress * segmentCount;
        var empty = new Pen(Track, thickness);
        var filled = new Pen(accent, thickness);
        for (int i = 0; i < segmentCount; i++)
        {
            double start = -Math.PI / 2 + i * segment + gap / 2;
            double length = segment - gap;
            DrawArc(empty, start, length);
            double fill = Math.Clamp(progress - i, 0, 1);
            if (fill > 0)
                DrawArc(filled, start, length * fill);
        }

        void DrawArc(IPen pen, double start, double length)
        {
            Point At(double angle) => bounds.Center + new Vector(Math.Cos(angle) * radius, Math.Sin(angle) * radius);
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(At(start), isFilled: false);
                path.ArcTo(At(start + length), new Size(radius, radius), 0, length > Math.PI, SweepDirection.Clockwise);
                path.EndFigure(isClosed: false);
            }
            context.DrawGeometry(null, pen, geometry);
        }
    }
}
