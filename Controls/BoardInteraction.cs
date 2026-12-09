using System;
using Avalonia;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;

namespace GMStudio.Controls;

internal sealed class BoardInteraction(BoardEditor editor)
{
    private sealed record WidgetHitZone(Rect Bounds, Action Activate, bool BringToFront = true);

    private const double MinimumObjectSize = 24;
    private Point _lastPointer;
    private ResizeHandle _resizeHandle;
    private Rect _editStartBounds;
    private Point _editStartPointer;
    private int _editStartIndex;
    private WidgetHitZone? _pressedZone;

    private Camera2D Camera => editor.Camera;
    private BoardObject? SelectedObject => editor.Selection;
    internal InteractionMode Mode { get; private set; }

    internal event Action<TextNoteObject>? EditNoteRequested;
    internal event Action<InitiativeTrackerObject>? EditInitiativeRequested;
    internal event Action<EnemyStatBlockObject>? EditEnemyRequested;

    internal ResizeHandle GetResizeCursor(Point point) => Mode switch
    {
        InteractionMode.Idle => BoardGeometry.HitTestResizeHandle(Camera, SelectedObject, point),
        InteractionMode.Resizing => _resizeHandle,
        _ => ResizeHandle.None
    };

    internal void Press(Point point, bool middleButton, int clickCount)
    {
        if (Mode != InteractionMode.Idle)
            return;

        if (middleButton)
        {
            Mode = InteractionMode.Panning;
            _lastPointer = point;
            return;
        }

        Point worldPoint = Camera.ScreenToWorld(point);
        _resizeHandle = GetResizeCursor(point);
        if (_resizeHandle == ResizeHandle.None)
            editor.SelectAt(worldPoint);

        if (SelectedObject is not { } selected || selected is ImageObject { IsLocked: true })
            return;

        if (_resizeHandle == ResizeHandle.None)
        {
            _pressedZone = HitTestWidget(selected, point, clickCount);
            if (_pressedZone != null)
            {
                Mode = InteractionMode.WidgetPress;
                return;
            }
        }

        Mode = _resizeHandle == ResizeHandle.None ? InteractionMode.Dragging : InteractionMode.Resizing;
        _editStartIndex = editor.BringToFront(selected);
        _editStartBounds = selected.Bounds;
        _editStartPointer = worldPoint;
    }

    private WidgetHitZone? HitTestWidget(BoardObject obj, Point point, int clickCount)
    {
        Rect bounds = BoardGeometry.GetScreenBounds(Camera, obj);
        if (obj is EnemyStatBlockObject enemy)
        {
            Rect edit = EnemyStatBlockLayout.EditBounds(bounds, Camera.Zoom);
            if (edit.Contains(point) || clickCount == 2)
                return new WidgetHitZone(edit.Contains(point) ? edit : bounds, () => EditEnemyRequested?.Invoke(enemy));
        }

        if (obj is DiceTrayObject tray)
        {
            double scale = Camera.Zoom;
            var dice = DiceTrayObject.Dice;
            for (int index = 0; index < dice.Length; index++)
            {
                Rect button = DiceTrayLayout.DieBounds(bounds, scale, index);
                if (button.Contains(point))
                {
                    int sides = dice[index];
                    return new WidgetHitZone(button, () => tray.SelectedDie = sides, BringToFront: false);
                }
            }

            for (int count = 1; count <= DiceTrayLayout.MaximumRollCount; count++)
            {
                Rect button = DiceTrayLayout.RollBounds(bounds, scale, count);
                if (button.Contains(point))
                {
                    int quantity = count;
                    return new WidgetHitZone(button, () => tray.Roll(quantity), BringToFront: false);
                }
            }
        }

        if (obj is InitiativeTrackerObject tracker)
        {
            foreach (var action in InitiativeTrackerLayout.Actions)
            {
                Rect button = InitiativeTrackerLayout.GetActionBounds(bounds, Camera.Zoom, action);
                if (button.Contains(point))
                    return new WidgetHitZone(button, () => ActivateTracker(tracker, action));
            }

            if (clickCount == 2)
                return new WidgetHitZone(bounds, () => EditInitiativeRequested?.Invoke(tracker));
        }

        if (obj is TextNoteObject note && clickCount == 2)
            return new WidgetHitZone(bounds, () => EditNoteRequested?.Invoke(note));

        return null;
    }

    private void ActivateTracker(InitiativeTrackerObject tracker, TrackerAction action)
    {
        if (action == TrackerAction.EditRoster)
        {
            EditInitiativeRequested?.Invoke(tracker);
            return;
        }

        editor.EditInitiative(tracker, action switch
        {
            TrackerAction.Step => tracker.State.Step(),
            TrackerAction.Sort => tracker.State.Sort(),
            _ => tracker.State.ClearInitiative()
        });
    }

    internal void Move(Point point)
    {
        switch (Mode)
        {
            case InteractionMode.Panning:
                Camera.Pan(point - _lastPointer);
                _lastPointer = point;
                break;

            case InteractionMode.Dragging:
                if (SelectedObject is { } selected)
                {
                    Point position = _editStartBounds.Position + (Camera.ScreenToWorld(point) - _editStartPointer);
                    BoardEditor.PreviewBounds(selected, new Rect(position, _editStartBounds.Size));
                }
                break;

            case InteractionMode.Resizing:
                ResizeSelection(Camera.ScreenToWorld(point));
                break;
        }
    }

    internal Action? Release(Point point)
    {
        Move(point);
        var zone = _pressedZone;
        var selected = SelectedObject;
        var viewport = new Rect(Camera.ViewportSize);
        EndGesture();

        if (zone == null || selected == null || !viewport.Contains(point) || !zone.Bounds.Contains(point)
            || editor.HitTest(Camera.ScreenToWorld(point)) != selected)
            return null;

        return () =>
        {
            if (zone.BringToFront)
            {
                int oldIndex = editor.BringToFront(selected);
                editor.CommitBoundsEdit(selected, selected.Bounds, oldIndex);
            }
            zone.Activate();
        };
    }

    internal void EndGesture()
    {
        var mode = Mode;
        Mode = InteractionMode.Idle;
        _resizeHandle = ResizeHandle.None;
        _pressedZone = null;

        if ((mode is InteractionMode.Dragging or InteractionMode.Resizing) && SelectedObject is { } selected)
            editor.CommitBoundsEdit(selected, _editStartBounds, _editStartIndex);
        else if (mode == InteractionMode.Panning)
            editor.NotifyCameraChanged();
    }

    internal void Zoom(Point point, double wheelDelta)
    {
        if (Mode == InteractionMode.WidgetPress)
            return;

        Camera.ZoomAt(point, Math.Pow(1.15, wheelDelta));
        editor.NotifyCameraChanged();
    }

    private void ResizeSelection(Point worldPoint)
    {
        if (SelectedObject == null)
            return;

        Vector delta = worldPoint - _editStartPointer;
        if (delta == default)
        {
            BoardEditor.PreviewBounds(SelectedObject, _editStartBounds);
            return;
        }

        if (SelectedObject is ImageObject image)
        {
            ResizeImage(image, delta);
            return;
        }

        double left = _editStartBounds.Left;
        double right = _editStartBounds.Right;
        double top = _editStartBounds.Top;
        double bottom = _editStartBounds.Bottom;
        var (minimumWidth, minimumHeight) = SelectedObject switch
        {
            InitiativeTrackerObject => (InitiativeTrackerObject.MinimumWidth, InitiativeTrackerObject.MinimumHeight),
            DiceTrayObject => (DiceTrayObject.MinimumWidth, DiceTrayObject.MinimumHeight),
            EnemyStatBlockObject => (EnemyStatBlockObject.MinimumWidth, EnemyStatBlockObject.MinimumHeight),
            _ => (MinimumObjectSize, MinimumObjectSize)
        };

        if (_resizeHandle is ResizeHandle.TopLeft or ResizeHandle.Left or ResizeHandle.BottomLeft)
            left = Math.Min(left + delta.X, right - minimumWidth);
        if (_resizeHandle is ResizeHandle.TopRight or ResizeHandle.Right or ResizeHandle.BottomRight)
            right = Math.Max(right + delta.X, left + minimumWidth);
        if (_resizeHandle is ResizeHandle.TopLeft or ResizeHandle.Top or ResizeHandle.TopRight)
            top = Math.Min(top + delta.Y, bottom - minimumHeight);
        if (_resizeHandle is ResizeHandle.BottomLeft or ResizeHandle.Bottom or ResizeHandle.BottomRight)
            bottom = Math.Max(bottom + delta.Y, top + minimumHeight);

        var size = new Size(
            left == _editStartBounds.Left && right == _editStartBounds.Right
                ? _editStartBounds.Width : right - left,
            top == _editStartBounds.Top && bottom == _editStartBounds.Bottom
                ? _editStartBounds.Height : bottom - top);
        BoardEditor.PreviewBounds(SelectedObject, new Rect(new Point(left, top), size));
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
        BoardEditor.PreviewBounds(image, new Rect(position, size));
    }
}
