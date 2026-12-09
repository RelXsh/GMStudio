using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;

namespace GMStudio.Controls;

internal sealed class BoardRenderer(Camera2D camera)
{
    private readonly Camera2D _camera = camera;

    internal void Render(DrawingContext context, IReadOnlyList<BoardObject> objects, BoardObject? selected)
    {
        var viewport = new Rect(_camera.ViewportSize);
        context.FillRectangle(BackgroundBrush, viewport);
        DrawGrid(context);
        DrawObjects(context, objects, viewport);
        DrawSelection(context, selected);
    }

    private static readonly Pen SelectionPen = new(Brushes.DeepSkyBlue, 2);

    private static readonly IBrush BackgroundBrush =
        new SolidColorBrush(Color.Parse("#18181B"));

    private static readonly IBrush GridBrush =
        new SolidColorBrush(Color.Parse("#52525B"));

    private void DrawObjects(DrawingContext context, IReadOnlyList<BoardObject> objects, Rect viewport)
    {
        foreach (var obj in objects)
        {
            Rect bounds = BoardGeometry.GetScreenBounds(_camera, obj);
            if (!bounds.Intersects(viewport))
                continue;

            if (obj is TextNoteObject note)
                DrawTextNote(context, note, bounds);
            else if (obj is ImageObject image)
                context.DrawImage(image.Bitmap, bounds);
            else if (obj is InitiativeTrackerObject tracker)
                DrawInitiativeTracker(context, tracker, bounds);
            else
                context.DrawRectangle(Brushes.SlateBlue, null, bounds);
        }
    }

    private static readonly IBrush NoteBackground = new SolidColorBrush(Color.Parse("#FFF0BC"));
    private static readonly IBrush NoteForeground = new SolidColorBrush(Color.Parse("#292317"));
    private static readonly IBrush TrackerBackground = new SolidColorBrush(Color.Parse("#252933"));
    private static readonly IBrush TrackerButton = new SolidColorBrush(Color.Parse("#39465B"));
    private static readonly IBrush TrackerActive = new SolidColorBrush(Color.Parse("#315963"));
    private void DrawInitiativeTracker(DrawingContext context, InitiativeTrackerObject tracker, Rect bounds)
    {
        double scale = _camera.Zoom;
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(TrackerBackground, null, bounds);
        DrawTrackerText(context, "Initiative", new Rect(bounds.X + 10 * scale, bounds.Y + 7 * scale,
            bounds.Width - 20 * scale, 22 * scale), 15 * scale);

        foreach (var action in InitiativeTrackerLayout.Actions)
        {
            Rect button = InitiativeTrackerLayout.GetActionBounds(bounds, scale, action);
            context.DrawRectangle(TrackerButton, null, button, 4 * scale, 4 * scale);
            DrawTrackerText(context, InitiativeTrackerLayout.GetLabel(action), button.Deflate(new Thickness(4 * scale)),
                11 * scale, TextAlignment.Center);
        }

        var state = tracker.State;
        double rowHeight = 24 * scale;
        int visible = Math.Max(1, (int)Math.Min(int.MaxValue, (bounds.Height - 74 * scale) / rowHeight));
        int first = Math.Max(0, state.ActiveIndex - visible + 1);
        for (int index = first; index < state.Entries.Length && index - first < visible; index++)
        {
            var entry = state.Entries[index];
            var row = new Rect(bounds.X + 10 * scale, bounds.Y + 69 * scale + (index - first) * rowHeight,
                bounds.Width - 20 * scale, rowHeight);
            if (entry.Id == state.ActiveId)
                context.DrawRectangle(TrackerActive, null, row);

            DrawTrackerText(context, entry.Name, new Rect(row.X + 5 * scale, row.Y + 3 * scale,
                row.Width - 66 * scale, row.Height - 3 * scale), 13 * scale);
            DrawTrackerText(context, entry.Initiative?.ToString() ?? "—",
                new Rect(row.Right - 57 * scale, row.Y + 3 * scale, 52 * scale, row.Height - 3 * scale),
                13 * scale, TextAlignment.Right);
        }

        if (state.Entries.Length == 0)
            DrawTrackerText(context, "No combatants", new Rect(bounds.X + 10 * scale, bounds.Y + 72 * scale,
                bounds.Width - 20 * scale, 22 * scale), 13 * scale);
    }

    private static void DrawTrackerText(DrawingContext context, string text, Rect bounds, double fontSize,
        TextAlignment alignment = TextAlignment.Left)
    {
        using var layout = new TextLayout(text, Typeface.Default, fontSize, Brushes.White,
            textAlignment: alignment, textTrimming: TextTrimming.CharacterEllipsis,
            maxWidth: bounds.Width, maxHeight: bounds.Height, maxLines: 1);
        layout.Draw(context, bounds.Position);
    }

    private void DrawTextNote(DrawingContext context, TextNoteObject note, Rect bounds)
    {
        context.DrawRectangle(NoteBackground, null, bounds);
        if (note.Text.Length == 0)
            return;

        double scale = _camera.Zoom;
        Rect content = bounds.Deflate(new Thickness(10 * scale));
        if (content.Width <= 0 || content.Height <= 0)
            return;

        using var clip = context.PushClip(content);
        using var layout = new TextLayout(note.Text, Typeface.Default, 14 * scale,
            NoteForeground, textWrapping: TextWrapping.Wrap, textTrimming: TextTrimming.CharacterEllipsis,
            maxWidth: content.Width, maxHeight: content.Height);
        layout.Draw(context, content.Position);
    }

    private void DrawSelection(DrawingContext context, BoardObject? selected)
    {
        if (selected == null)
            return;

        Rect bounds = BoardGeometry.GetScreenBounds(_camera, selected);

        context.DrawRectangle(null, SelectionPen, bounds);

        foreach (var handle in BoardGeometry.GetResizeHandles(selected, bounds).Values)
        {
            context.DrawRectangle(
                Brushes.White,
                SelectionPen,
                handle
            );
        }
    }

    private void DrawGrid(DrawingContext context)
    {
        double step = 32;

        // Adaptive grid density
        while (step * _camera.Zoom < 16)
            step *= 2;

        while (step * _camera.Zoom > 64)
            step /= 2;

        Point min = _camera.ScreenToWorld(new Point(0, 0));

        Point max = _camera.ScreenToWorld(
            new Point(_camera.ViewportSize.Width, _camera.ViewportSize.Height)
        );

        double startX = Math.Floor(min.X / step) * step;
        double startY = Math.Floor(min.Y / step) * step;

        for (double x = startX; x <= max.X; x += step)
        {
            for (double y = startY; y <= max.Y; y += step)
            {
                Point screen = _camera.WorldToScreen(
                    new Point(x, y)
                );

                context.DrawEllipse(
                    GridBrush, null, screen, 1, 1
                );
            }
        }
    }
}
