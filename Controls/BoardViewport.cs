using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using System.Linq;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;
using System;
using System.Collections.Generic;

namespace GMStudio.Controls;

public class BoardViewport : Control
{
    private readonly BoardScene _scene = new();
    private readonly Camera2D _camera = new();

    private static readonly Pen SelectionPen =
    new Pen(Brushes.DeepSkyBlue, 2);

    private BoardObject? _selectedObject;
    private InteractionMode _mode = InteractionMode.Idle;
    private IPointer? _activePointer;
    private readonly Stack<BoardEdit> _undoHistory = new();
    private readonly Stack<BoardEdit> _redoHistory = new();
    private ResizeHandle _resizeHandle;
    private Rect _editStartBounds;
    private Point _editStartPointer;
    private int _editStartIndex;

    private const double MinimumObjectSize = 24;
    private static readonly Cursor HorizontalResizeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor VerticalResizeCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor NorthwestResizeCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor NortheastResizeCursor = new(StandardCursorType.TopRightCorner);

    private Point _lastPointer;

    private sealed record BoardEdit(Action Undo, Action Redo);

    public static readonly DirectProperty<BoardViewport, bool> HasSelectionProperty =
        AvaloniaProperty.RegisterDirect<BoardViewport, bool>(nameof(HasSelection), board => board.HasSelection);

    internal event EventHandler? DocumentChanged;
    internal event Action<TextNoteObject>? EditNoteRequested;
    internal event Action<InitiativeTrackerObject>? EditInitiativeRequested;
    internal bool IsInteracting => _mode != InteractionMode.Idle;
    internal (object? Edit, Point Position, double Zoom) DocumentState =>
        (_undoHistory.TryPeek(out var edit) ? edit : null, _camera.Position, _camera.Zoom);

    internal BoardDocument CaptureDocument() => BoardDocument.Capture(_scene.Objects, _camera);

    internal void ReplaceDocument(BoardDocument document)
    {
        var objects = document.CreateObjects();
        _scene.Objects.Clear();
        _scene.Objects.AddRange(objects);
        _camera.RestoreView(new Point(document.Camera.X, document.Camera.Y), document.Camera.Zoom);
        _undoHistory.Clear();
        _redoHistory.Clear();
        SetSelection(null);
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    private bool _hasSelection;
    public bool HasSelection => _hasSelection;

    private static readonly IBrush BackgroundBrush =
        new SolidColorBrush(Color.Parse("#18181B"));

    private static readonly IBrush GridBrush =
        new SolidColorBrush(Color.Parse("#52525B"));

    public BoardViewport()
    {
        ClipToBounds = true;
        Focusable = true;
        _scene.Objects.Add(new RectangleObject
        {
            Position = new Point(-250, -100),
            Size = new Size(200, 150)
        });

        _scene.Objects.Add(new RectangleObject
        {
            Position = new Point(100, 50),
            Size = new Size(250, 180)
        });
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        _camera.ViewportSize = Bounds.Size;

        context.FillRectangle(
            BackgroundBrush,
            new Rect(Bounds.Size)
        );

        DrawGrid(context);
        DrawObjects(context);
        DrawSelection(context);
    }

    private Rect GetScreenBounds(BoardObject obj)
    {
        return new Rect(
            _camera.WorldToScreen(obj.Position),
            new Size(
                obj.Size.Width * _camera.Zoom,
                obj.Size.Height * _camera.Zoom
            )
        );
    }

    private Dictionary<ResizeHandle, Rect> GetResizeHandles(Rect bounds)
    {
        const double size = 8;

        Rect Handle(double x, double y) =>
            new Rect(x - size / 2, y - size / 2, size, size);

        double cx = bounds.X + bounds.Width / 2;
        double cy = bounds.Y + bounds.Height / 2;

        var handles = new Dictionary<ResizeHandle, Rect>()
        {
            [ResizeHandle.TopLeft] =
                Handle(bounds.Left, bounds.Top),

            [ResizeHandle.Top] =
                Handle(cx, bounds.Top),

            [ResizeHandle.TopRight] =
                Handle(bounds.Right, bounds.Top),

            [ResizeHandle.Right] =
                Handle(bounds.Right, cy),

            [ResizeHandle.BottomRight] =
                Handle(bounds.Right, bounds.Bottom),

            [ResizeHandle.Bottom] =
                Handle(cx, bounds.Bottom),

            [ResizeHandle.BottomLeft] =
                Handle(bounds.Left, bounds.Bottom),

            [ResizeHandle.Left] =
                Handle(bounds.Left, cy)
        };

        if (_selectedObject is ImageObject image)
        {
            if (image.IsLocked)
                handles.Clear();
            else
            {
                handles.Remove(ResizeHandle.Top);
                handles.Remove(ResizeHandle.Right);
                handles.Remove(ResizeHandle.Bottom);
                handles.Remove(ResizeHandle.Left);
            }
        }

        return handles;
    }

    private void DrawObjects(DrawingContext context)
    {
        foreach (var obj in _scene.Objects)
        {
            Rect bounds = GetScreenBounds(obj);
            if (!bounds.Intersects(new Rect(Bounds.Size)))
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
    private static readonly string[] TrackerActions = ["Step", "Sort", "Null everything", "Edit roster"];

    private Rect TrackerActionBounds(Rect bounds, int action)
    {
        double scale = _camera.Zoom;
        double width = (bounds.Width - 38 * scale) / TrackerActions.Length;
        return new Rect(bounds.X + 10 * scale + action * (width + 6 * scale), bounds.Y + 34 * scale,
            width, 28 * scale);
    }

    private void DrawInitiativeTracker(DrawingContext context, InitiativeTrackerObject tracker, Rect bounds)
    {
        double scale = _camera.Zoom;
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(TrackerBackground, null, bounds);
        DrawTrackerText(context, "Initiative", new Rect(bounds.X + 10 * scale, bounds.Y + 7 * scale,
            bounds.Width - 20 * scale, 22 * scale), 15 * scale);

        for (int action = 0; action < TrackerActions.Length; action++)
        {
            Rect button = TrackerActionBounds(bounds, action);
            context.DrawRectangle(TrackerButton, null, button, 4 * scale, 4 * scale);
            DrawTrackerText(context, TrackerActions[action], button.Deflate(new Thickness(4 * scale)),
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

    private void DrawSelection(DrawingContext context)
    {
        if (_selectedObject == null)
            return;

        Rect bounds = GetScreenBounds(_selectedObject);

        context.DrawRectangle(null, SelectionPen, bounds);

        foreach (var handle in GetResizeHandles(bounds).Values)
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
            new Point(Bounds.Width, Bounds.Height)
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

    private ResizeHandle HitTestResizeHandle(Point point)
    {
        if (_selectedObject == null)
            return ResizeHandle.None;

        // Small objects at low zoom can have overlapping handle rectangles.
        var closest = ResizeHandle.None;
        double closestDistance = double.PositiveInfinity;
        foreach (var (handle, bounds) in GetResizeHandles(GetScreenBounds(_selectedObject)))
        {
            if (!bounds.Contains(point))
                continue;

            Vector offset = point - bounds.Center;
            double distance = offset.X * offset.X + offset.Y * offset.Y;
            if (distance < closestDistance)
            {
                closest = handle;
                closestDistance = distance;
            }
        }

        return closest;
    }

    private void SetResizeCursor(ResizeHandle handle)
    {
        Cursor = handle switch
        {
            ResizeHandle.Left or ResizeHandle.Right => HorizontalResizeCursor,
            ResizeHandle.Top or ResizeHandle.Bottom => VerticalResizeCursor,
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => NorthwestResizeCursor,
            ResizeHandle.TopRight or ResizeHandle.BottomLeft => NortheastResizeCursor,
            _ => null
        };
    }

    private void ResizeSelection(Point worldPoint)
    {
        if (_selectedObject == null)
            return;

        Vector delta = worldPoint - _editStartPointer;
        if (delta == default)
        {
            ApplyBounds(_selectedObject, _editStartBounds);
            return;
        }

        if (_selectedObject is ImageObject image)
        {
            ResizeImage(image, delta);
            return;
        }

        double left = _editStartBounds.Left;
        double right = _editStartBounds.Right;
        double top = _editStartBounds.Top;
        double bottom = _editStartBounds.Bottom;
        double minimumWidth = _selectedObject is InitiativeTrackerObject
            ? InitiativeTrackerObject.MinimumWidth : MinimumObjectSize;
        double minimumHeight = _selectedObject is InitiativeTrackerObject
            ? InitiativeTrackerObject.MinimumHeight : MinimumObjectSize;

        if (_resizeHandle is ResizeHandle.TopLeft or ResizeHandle.Left or ResizeHandle.BottomLeft)
            left = Math.Min(left + delta.X, right - minimumWidth);
        if (_resizeHandle is ResizeHandle.TopRight or ResizeHandle.Right or ResizeHandle.BottomRight)
            right = Math.Max(right + delta.X, left + minimumWidth);
        if (_resizeHandle is ResizeHandle.TopLeft or ResizeHandle.Top or ResizeHandle.TopRight)
            top = Math.Min(top + delta.Y, bottom - minimumHeight);
        if (_resizeHandle is ResizeHandle.BottomLeft or ResizeHandle.Bottom or ResizeHandle.BottomRight)
            bottom = Math.Max(bottom + delta.Y, top + minimumHeight);

        _selectedObject.Position = new Point(left, top);
        _selectedObject.Size = new Size(
            left == _editStartBounds.Left && right == _editStartBounds.Right
                ? _editStartBounds.Width : right - left,
            top == _editStartBounds.Top && bottom == _editStartBounds.Bottom
                ? _editStartBounds.Height : bottom - top);
    }

    private void ResizeImage(ImageObject image, Vector delta)
    {
        bool fromLeft = _resizeHandle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft;
        bool fromTop = _resizeHandle is ResizeHandle.TopLeft or ResizeHandle.TopRight;
        Rect original = _editStartBounds;
        var diagonal = new Vector(fromLeft ? -original.Width : original.Width,
            fromTop ? -original.Height : original.Height);
        double minimumScale = Math.Min(1, MinimumObjectSize / Math.Min(original.Width, original.Height));
        double scale = Math.Max(minimumScale, 1 + (delta.X * diagonal.X + delta.Y * diagonal.Y)
            / (diagonal.X * diagonal.X + diagonal.Y * diagonal.Y));
        var size = new Size(original.Width * scale, original.Height * scale);
        var position = new Point(fromLeft ? original.Right - size.Width : original.Left,
            fromTop ? original.Bottom - size.Height : original.Top);
        ApplyBounds(image, new Rect(position, size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (_mode != InteractionMode.Idle)
            return;

        _camera.ViewportSize = Bounds.Size;
        var point = e.GetCurrentPoint(this);
        switch (point.Properties.PointerUpdateKind)
        {
            case PointerUpdateKind.MiddleButtonPressed:
                _mode = InteractionMode.Panning;
                _lastPointer = point.Position;
                SetResizeCursor(ResizeHandle.None);
                break;

            case PointerUpdateKind.LeftButtonPressed:
                Focus();
                Point worldPoint = _camera.ScreenToWorld(point.Position);
                _resizeHandle = HitTestResizeHandle(point.Position);
                if (_resizeHandle != ResizeHandle.None)
                {
                    _mode = InteractionMode.Resizing;
                    SetResizeCursor(_resizeHandle);
                }
                else
                {
                    SetSelection(_scene.HitTest(worldPoint));
                    if (_selectedObject != null && _selectedObject is not ImageObject { IsLocked: true })
                        _mode = InteractionMode.Dragging;

                    SetResizeCursor(ResizeHandle.None);
                }

                if (_mode != InteractionMode.Idle && _selectedObject != null)
                {
                    _editStartIndex = _scene.Objects.IndexOf(_selectedObject);
                    if (_editStartIndex != _scene.Objects.Count - 1)
                        MoveObject(_selectedObject, _scene.Objects.Count - 1);

                    _editStartBounds = _selectedObject.Bounds;
                    _editStartPointer = worldPoint;
                }

                InvalidateVisual();
                if (_mode == InteractionMode.Dragging && _selectedObject is InitiativeTrackerObject tracker
                    && HandleTrackerPress(tracker, point.Position, e.ClickCount == 2))
                {
                    e.Handled = true;
                    return;
                }

                if (e.ClickCount == 2 && _mode == InteractionMode.Dragging && _selectedObject is TextNoteObject note)
                {
                    EndInteraction();
                    e.Handled = true;
                    EditNoteRequested?.Invoke(note);
                    return;
                }
                break;

            default:
                return;
        }

        if (_mode != InteractionMode.Idle)
        {
            _activePointer = e.Pointer;
            e.Pointer.Capture(this);
        }

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (_activePointer != null && e.Pointer != _activePointer)
            return;

        _camera.ViewportSize = Bounds.Size;
        Point current = e.GetPosition(this);
        if (_mode == InteractionMode.Idle)
        {
            SetResizeCursor(HitTestResizeHandle(current));
            return;
        }

        UpdateInteraction(current);
        e.Handled = true;
    }

    private void UpdateInteraction(Point current)
    {
        switch (_mode)
        {
            case InteractionMode.Panning:
                _camera.Pan(current - _lastPointer);
                _lastPointer = current;
                break;

            case InteractionMode.Dragging:
                if (_selectedObject != null)
                    _selectedObject.Position = _editStartBounds.Position
                        + (_camera.ScreenToWorld(current) - _editStartPointer);
                break;

            case InteractionMode.Resizing:
                ResizeSelection(_camera.ScreenToWorld(current));
                break;
        }

        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (e.Pointer != _activePointer)
            return;

        var point = e.GetCurrentPoint(this);
        var release = _mode == InteractionMode.Panning
            ? PointerUpdateKind.MiddleButtonReleased
            : PointerUpdateKind.LeftButtonReleased;
        if (point.Properties.PointerUpdateKind != release)
            return;

        _camera.ViewportSize = Bounds.Size;
        UpdateInteraction(point.Position);
        EndInteraction();
        if (e.Pointer.Captured == this)
            e.Pointer.Capture(null);

        if (new Rect(Bounds.Size).Contains(point.Position))
            SetResizeCursor(HitTestResizeHandle(point.Position));

        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer == _activePointer)
            EndInteraction();
    }

    private void SetSelection(BoardObject? obj)
    {
        _selectedObject = obj;
        SetAndRaise(HasSelectionProperty, ref _hasSelection, obj != null);
    }

    public void AddRectangle() => AddObject(new RectangleObject());

    internal void AddImage(byte[] data) => AddObject(new ImageObject(data));

    internal void AddInitiativeTracker(InitiativeState state) =>
        AddObject(new InitiativeTrackerObject { State = state });

    internal void EditInitiative(InitiativeTrackerObject tracker, InitiativeState state)
    {
        if (IsInteracting || !_scene.Objects.Contains(tracker))
            return;

        var before = tracker.State;
        if (before.ActiveId == state.ActiveId && before.Entries.SequenceEqual(state.Entries))
            return;

        tracker.State = state;
        RecordEdit(new BoardEdit(() => tracker.State = before, () => tracker.State = state));
        InvalidateVisual();
    }

    private bool HandleTrackerPress(InitiativeTrackerObject tracker, Point point, bool doubleClick)
    {
        Rect bounds = GetScreenBounds(tracker);
        for (int action = 0; action < TrackerActions.Length; action++)
        {
            if (!TrackerActionBounds(bounds, action).Contains(point))
                continue;

            EndInteraction();
            if (action == 3)
                EditInitiativeRequested?.Invoke(tracker);
            else
                EditInitiative(tracker, action switch
                {
                    0 => tracker.State.Step(),
                    1 => tracker.State.Sort(),
                    _ => tracker.State.ClearInitiative()
                });
            return true;
        }

        if (!doubleClick)
            return false;

        EndInteraction();
        EditInitiativeRequested?.Invoke(tracker);
        return true;
    }

    internal void AddNote(string text) => AddObject(new TextNoteObject { Text = text });

    internal void EditNote(TextNoteObject note, string text)
    {
        if (IsInteracting || !_scene.Objects.Contains(note) || note.Text == text)
            return;

        string before = note.Text;
        note.Text = text;
        RecordEdit(new BoardEdit(() => note.Text = before, () => note.Text = text));
        InvalidateVisual();
    }

    private void AddObject(BoardObject obj)
    {
        if (_mode != InteractionMode.Idle)
            return;

        _camera.ViewportSize = Bounds.Size;
        Point center = _camera.ScreenToWorld(new Rect(Bounds.Size).Center);
        obj.Position = center - new Vector(obj.Size.Width / 2, obj.Size.Height / 2);
        int index = _scene.Objects.Count;

        InsertObject(obj, index);
        RecordEdit(new BoardEdit(() => RemoveObject(obj), () => InsertObject(obj, index)));
        Focus();
    }

    public bool DeleteSelection()
    {
        if (_mode != InteractionMode.Idle || _selectedObject is not { } obj)
            return false;

        int index = _scene.Objects.IndexOf(obj);
        RemoveObject(obj);
        RecordEdit(new BoardEdit(() => InsertObject(obj, index), () => RemoveObject(obj)));
        Focus();
        return true;
    }

    private void MoveObject(BoardObject obj, int index)
    {
        _scene.Objects.Remove(obj);
        _scene.Objects.Insert(index, obj);
    }

    private void InsertObject(BoardObject obj, int index)
    {
        _scene.Objects.Insert(index, obj);
        SetSelection(obj);
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    private void RemoveObject(BoardObject obj)
    {
        _scene.Objects.Remove(obj);
        if (_selectedObject == obj)
            SetSelection(null);

        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    private void RecordEdit(BoardEdit edit)
    {
        _undoHistory.Push(edit);
        _redoHistory.Clear();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (_mode != InteractionMode.Idle || e.Handled)
            return;

        if (e.Key == Key.L && e.KeyModifiers == KeyModifiers.None && _selectedObject is ImageObject image)
        {
            bool before = image.IsLocked;
            image.IsLocked = !before;
            RecordEdit(new BoardEdit(() => image.IsLocked = before, () => image.IsLocked = !before));
            SetResizeCursor(ResizeHandle.None);
            InvalidateVisual();
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None && _selectedObject is TextNoteObject note)
        {
            e.Handled = true;
            EditNoteRequested?.Invoke(note);
        }
        else if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None)
            e.Handled = DeleteSelection();
        else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
            e.Handled = ApplyHistory(_undoHistory, _redoHistory, undo: true);
        else if ((e.Key == Key.Y && e.KeyModifiers == KeyModifiers.Control)
                 || (e.Key == Key.Z && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)))
            e.Handled = ApplyHistory(_redoHistory, _undoHistory, undo: false);
    }

    private bool ApplyHistory(Stack<BoardEdit> source, Stack<BoardEdit> destination, bool undo)
    {
        if (!source.TryPop(out var edit))
            return false;

        if (undo)
            edit.Undo();
        else
            edit.Redo();
        destination.Push(edit);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
        return true;
    }

    private static void ApplyBounds(BoardObject obj, Rect bounds)
    {
        obj.Position = bounds.Position;
        obj.Size = bounds.Size;
    }

    private void ApplyObjectEdit(BoardObject obj, Rect bounds, int index)
    {
        ApplyBounds(obj, bounds);
        if (_scene.Objects.IndexOf(obj) != index)
            MoveObject(obj, index);
    }

    private void EndInteraction()
    {
        if ((_mode is InteractionMode.Dragging or InteractionMode.Resizing)
            && _selectedObject is { } selected)
        {
            Rect before = _editStartBounds;
            Rect after = selected.Bounds;
            int previousIndex = _editStartIndex;
            int frontIndex = _scene.Objects.Count - 1;
            if (before != after || previousIndex != frontIndex)
            {
                RecordEdit(new BoardEdit(
                    () => ApplyObjectEdit(selected, before, previousIndex),
                    () => ApplyObjectEdit(selected, after, frontIndex)));
            }
        }

        if (_mode == InteractionMode.Panning)
            DocumentChanged?.Invoke(this, EventArgs.Empty);

        _activePointer = null;
        _mode = InteractionMode.Idle;
        _resizeHandle = ResizeHandle.None;
        SetResizeCursor(ResizeHandle.None);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_mode == InteractionMode.Idle)
            SetResizeCursor(ResizeHandle.None);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        _camera.ViewportSize = Bounds.Size;
        Point current = e.GetPosition(this);
        double factor = Math.Pow(1.15, e.Delta.Y);

        _camera.ZoomAt(current, factor);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
        if (_mode == InteractionMode.Idle)
            SetResizeCursor(HitTestResizeHandle(current));

        InvalidateVisual();
        e.Handled = true;
    }
}
