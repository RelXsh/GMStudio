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

internal sealed class BoardRenderer(Camera2D camera, AudioService? audio = null)
{
    private readonly Camera2D _camera = camera;
    private readonly MarkdownNoteRenderer _noteRenderer = new();

    internal void Render(DrawingContext context, IReadOnlyList<BoardObject> objects,
        IReadOnlyList<BoardObject> selection, Rect? marquee)
    {
        var viewport = new Rect(_camera.ViewportSize);
        context.FillRectangle(BackgroundBrush, viewport);
        DrawGrid(context);
        DrawObjects(context, objects, viewport);
        DrawSelection(context, selection);
        if (marquee is { } area)
            context.DrawRectangle(MarqueeBrush, SelectionPen, BoardGeometry.GetScreenBounds(_camera, area));
    }

    private static readonly Pen SelectionPen = new(Brushes.DeepSkyBlue, 2);
    private static readonly Pen GroupMemberPen = new(Brushes.DeepSkyBlue, 1);
    private static readonly IBrush MarqueeBrush = new SolidColorBrush(Color.FromArgb(42, 0, 191, 255));

    private static readonly IBrush BackgroundBrush =
        new SolidColorBrush(Color.Parse("#18181B"));

    private static readonly IBrush GridBrush =
        new SolidColorBrush(Color.Parse("#52525B"));

    internal static IEnumerable<BoardObject> ObjectPaintOrder(IReadOnlyList<BoardObject> objects)
    {
        foreach (var obj in objects)
        {
            if (obj is StageObject)
                yield return obj;
        }

        foreach (var obj in objects)
        {
            if (obj is not (StageObject or ImageObject { IsMini: true }))
                yield return obj;
        }

        foreach (var obj in objects)
        {
            if (obj is ImageObject { IsMini: true })
                yield return obj;
        }
    }

    private void DrawObjects(DrawingContext context, IReadOnlyList<BoardObject> objects, Rect viewport)
    {
        foreach (var obj in ObjectPaintOrder(objects))
        {
            Rect bounds = BoardGeometry.GetScreenBounds(_camera, obj);
            if (!bounds.Intersects(viewport))
                continue;

            if (obj is StageObject stage)
                DrawStage(context, stage, bounds);
            else if (obj is TextNoteObject note)
                _noteRenderer.Draw(context, note, bounds, _camera.Zoom * note.LayoutScale);
            else if (obj is ImageObject image)
            {
                if (image.IsMini)
                {
                    Rect circle = ImageObject.CenterSquare(bounds);
                    Rect source = ImageObject.CenterSquare(image.VisiblePixels.SourceBounds(image.Bitmap));
                    using var clip = context.PushGeometryClip(new EllipseGeometry(circle));
                    context.DrawImage(image.Bitmap, source, circle);
                }
                else if (image.Crop is { } crop)
                    context.DrawImage(image.Bitmap, crop.SourceBounds(image.Bitmap), bounds);
                else
                    context.DrawImage(image.Bitmap, bounds);
            }
            else if (obj is InitiativeTrackerObject tracker)
                DrawInitiativeTracker(context, tracker, bounds);
            else if (obj is DiceTrayObject tray)
                DrawDiceTray(context, tray, bounds);
            else if (obj is CounterObject counter)
                CounterRenderer.Draw(context, counter, bounds, _camera.Zoom * counter.LayoutScale);
            else if (obj is AudioObject track)
                AudioWidgetLayout.Draw(context, track, bounds, _camera.Zoom * track.LayoutScale,
                    audio?.Get(track.Id) ?? AudioStatus.Stopped);
            else if (obj is EnemyStatBlockObject enemy)
                DrawEnemyStatBlock(context, enemy, bounds);
            else
                context.DrawRectangle(Brushes.SlateBlue, null, bounds);
        }
    }

    private void DrawStage(DrawingContext context, StageObject stage, Rect bounds)
    {
        Color color = Color.FromUInt32(stage.Style.Color);
        var fill = new SolidColorBrush(Color.FromArgb(34, color.R, color.G, color.B));
        var headerFill = new SolidColorBrush(Color.FromArgb(192, color.R, color.G, color.B));
        var border = new Pen(new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B)), 2);
        context.DrawRectangle(fill, border, bounds);
        Rect header = BoardGeometry.GetScreenBounds(_camera, stage.HeaderBounds);
        context.DrawRectangle(headerFill, null, header);

        double scale = _camera.Zoom;
        using var clip = context.PushClip(header);
        double badgeWidth = stage.Style.Hotkey.HasValue ? 36 * scale : 0;
        IBrush titleBrush = color.R * 299 + color.G * 587 + color.B * 114 >= 160_000
            ? Brushes.Black : Brushes.White;
        DrawWidgetText(context, stage.Style.Title,
            new Rect(header.X + 9 * scale, header.Y + 7 * scale, header.Width - 18 * scale - badgeWidth,
                header.Height - 7 * scale), 15 * scale, foreground: titleBrush);
        if (stage.Style.Hotkey is int number)
        {
            var badge = new Rect(header.Right - 33 * scale, header.Y + 5 * scale, 25 * scale, 24 * scale);
            context.DrawRectangle(TrackerBackground, null, badge, 3 * scale, 3 * scale);
            DrawWidgetText(context, number.ToString(), badge.Deflate(new Thickness(2 * scale)),
                14 * scale, TextAlignment.Center);
        }
    }

    private static readonly IBrush TrackerBackground = new SolidColorBrush(Color.Parse("#252933"));
    private static readonly IBrush TrackerButton = new SolidColorBrush(Color.Parse("#39465B"));
    private static readonly IBrush TrackerActive = new SolidColorBrush(Color.Parse("#315963"));
    private void DrawEnemyStatBlock(DrawingContext context, EnemyStatBlockObject enemy, Rect bounds)
    {
        double scale = _camera.Zoom * enemy.LayoutScale;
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
        double scale = _camera.Zoom * tray.LayoutScale;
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
        double scale = _camera.Zoom * tracker.LayoutScale;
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

    internal static void DrawWidgetText(DrawingContext context, string text, Rect bounds, double fontSize,
        TextAlignment alignment = TextAlignment.Left, IBrush? foreground = null)
    {
        using var layout = new TextLayout(text, Typeface.Default, fontSize, foreground ?? Brushes.White,
            textAlignment: alignment, textTrimming: TextTrimming.CharacterEllipsis,
            maxWidth: bounds.Width, maxHeight: bounds.Height, maxLines: 1);
        layout.Draw(context, bounds.Position);
    }

    private void DrawSelection(DrawingContext context, IReadOnlyList<BoardObject> selection)
    {
        if (selection.Count == 0)
            return;

        if (selection.Count > 1)
        {
            foreach (var member in selection)
                context.DrawRectangle(null, GroupMemberPen, BoardGeometry.GetScreenBounds(_camera, member));
        }

        Rect bounds = BoardGeometry.GetScreenBounds(_camera, BoardGeometry.GetSelectionBounds(selection));
        context.DrawRectangle(null, SelectionPen, bounds);

        foreach (var handle in BoardGeometry.GetResizeHandles(selection, bounds).Values)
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
