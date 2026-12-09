using System;
using System.Collections.Generic;
using System.Linq;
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
            else if (obj is DiceTrayObject tray)
                DrawDiceTray(context, tray, bounds);
            else if (obj is EnemyStatBlockObject enemy)
                DrawEnemyStatBlock(context, enemy, bounds);
            else
                context.DrawRectangle(Brushes.SlateBlue, null, bounds);
        }
    }

    private static readonly IBrush NoteBackground = new SolidColorBrush(Color.Parse("#FFF0BC"));
    private static readonly IBrush NoteForeground = new SolidColorBrush(Color.Parse("#292317"));
    private static readonly IBrush TrackerBackground = new SolidColorBrush(Color.Parse("#252933"));
    private static readonly IBrush TrackerButton = new SolidColorBrush(Color.Parse("#39465B"));
    private static readonly IBrush TrackerActive = new SolidColorBrush(Color.Parse("#315963"));
    private void DrawEnemyStatBlock(DrawingContext context, EnemyStatBlockObject enemy, Rect bounds)
    {
        double scale = _camera.Zoom;
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(TrackerBackground, null, bounds);

        var state = enemy.State;
        var portrait = new Rect(bounds.X + 10 * scale, bounds.Y + 10 * scale, 52 * scale, 52 * scale);
        if (state.Portrait is { } image)
        {
            Size size = image.Bitmap.Size;
            double side = Math.Min(size.Width, size.Height);
            var source = new Rect((size.Width - side) / 2, (size.Height - side) / 2, side, side);
            context.DrawImage(image.Bitmap, source, portrait);
        }
        else
        {
            context.DrawRectangle(TrackerButton, null, portrait);
            DrawWidgetText(context, "—", portrait.Deflate(new Thickness(6 * scale)), 15 * scale, TextAlignment.Center);
        }

        Rect edit = EnemyStatBlockLayout.EditBounds(bounds, scale);
        context.DrawRectangle(TrackerButton, null, edit, 4 * scale, 4 * scale);
        DrawWidgetText(context, "Edit", edit.Deflate(new Thickness(4 * scale)), 12 * scale, TextAlignment.Center);
        DrawWidgetText(context, state.Name, new Rect(portrait.Right + 10 * scale, bounds.Y + 14 * scale,
            edit.Left - portrait.Right - 18 * scale, 28 * scale), 17 * scale);

        const double rowHeight = 23;
        int capacity = Math.Max(0, (int)Math.Min(int.MaxValue, (bounds.Height / scale - 78) / rowHeight));
        int shown = state.Properties.Length > capacity ? Math.Max(0, capacity - 1) : state.Properties.Length;
        double textWidth = bounds.Width - 20 * scale;
        double keyWidth = textWidth * 0.41;
        for (int i = 0; i < shown; i++)
        {
            var property = state.Properties[i];
            var row = new Rect(bounds.X + 10 * scale, bounds.Y + (70 + i * rowHeight) * scale,
                textWidth, rowHeight * scale);
            if (i % 2 == 0)
                context.DrawRectangle(TrackerButton, null, row);
            DrawWidgetText(context, property.Name, new Rect(row.X + 4 * scale, row.Y + 3 * scale,
                keyWidth - 8 * scale, row.Height - 3 * scale), 13 * scale);
            DrawWidgetText(context, property.Value, new Rect(row.X + keyWidth, row.Y + 3 * scale,
                row.Width - keyWidth - 4 * scale, row.Height - 3 * scale), 13 * scale);
        }

        if (shown < state.Properties.Length || shown == 0)
        {
            string message = state.Properties.Length == 0 ? "No properties" : $"+{state.Properties.Length - shown} more";
            DrawWidgetText(context, message, new Rect(bounds.X + 10 * scale, bounds.Y + (73 + shown * rowHeight) * scale,
                textWidth, rowHeight * scale), 12 * scale);
        }
    }

    private void DrawDiceTray(DrawingContext context, DiceTrayObject tray, Rect bounds)
    {
        double scale = _camera.Zoom;
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(TrackerBackground, null, bounds);
        DrawWidgetText(context, "Dice tray", new Rect(bounds.X + 10 * scale, bounds.Y + 7 * scale,
            bounds.Width - 20 * scale, 22 * scale), 15 * scale);

        var dice = DiceTrayObject.Dice;
        for (int index = 0; index < dice.Length; index++)
        {
            Rect button = DiceTrayLayout.DieBounds(bounds, scale, index);
            var brush = dice[index] == tray.SelectedDie ? TrackerActive : TrackerButton;
            context.DrawRectangle(brush, null, button, 4 * scale, 4 * scale);
            DrawWidgetText(context, $"d{dice[index]}", button.Deflate(new Thickness(4 * scale)),
                12 * scale, TextAlignment.Center);
        }

        for (int count = 1; count <= DiceTrayLayout.MaximumRollCount; count++)
        {
            Rect button = DiceTrayLayout.RollBounds(bounds, scale, count);
            context.DrawRectangle(TrackerButton, null, button, 4 * scale, 4 * scale);
            DrawWidgetText(context, $"Roll {count}", button.Deflate(new Thickness(4 * scale)),
                12 * scale, TextAlignment.Center);
        }

        string result = tray.LastRoll is { } roll
            ? $"{roll.Values.Length}d{roll.Sides}    {string.Join(" + ", roll.Values)} = {roll.Values.Sum()}"
            : "No rolls yet";
        DrawWidgetText(context, result, new Rect(bounds.X + 10 * scale, bounds.Y + 104 * scale,
            bounds.Width - 20 * scale, 26 * scale), 14 * scale);
    }

    private void DrawInitiativeTracker(DrawingContext context, InitiativeTrackerObject tracker, Rect bounds)
    {
        double scale = _camera.Zoom;
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(TrackerBackground, null, bounds);
        DrawWidgetText(context, "Initiative", new Rect(bounds.X + 10 * scale, bounds.Y + 7 * scale,
            bounds.Width - 20 * scale, 22 * scale), 15 * scale);

        foreach (var action in InitiativeTrackerLayout.Actions)
        {
            Rect button = InitiativeTrackerLayout.GetActionBounds(bounds, scale, action);
            context.DrawRectangle(TrackerButton, null, button, 4 * scale, 4 * scale);
            DrawWidgetText(context, InitiativeTrackerLayout.GetLabel(action), button.Deflate(new Thickness(4 * scale)),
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

            DrawWidgetText(context, entry.Name, new Rect(row.X + 5 * scale, row.Y + 3 * scale,
                row.Width - 66 * scale, row.Height - 3 * scale), 13 * scale);
            DrawWidgetText(context, entry.Initiative?.ToString() ?? "—",
                new Rect(row.Right - 57 * scale, row.Y + 3 * scale, 52 * scale, row.Height - 3 * scale),
                13 * scale, TextAlignment.Right);
        }

        if (state.Entries.Length == 0)
            DrawWidgetText(context, "No combatants", new Rect(bounds.X + 10 * scale, bounds.Y + 72 * scale,
                bounds.Width - 20 * scale, 22 * scale), 13 * scale);
    }

    private static void DrawWidgetText(DrawingContext context, string text, Rect bounds, double fontSize,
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
