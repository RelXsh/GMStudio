using System;
using System.Linq;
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
    private BoardObject? _pressedWidget;
    private BoardEditor.ObjectTransform[]? _groupStart;
    private Point _marqueeStartScreen;
    private bool _marqueeAdditive;

    private Camera2D Camera => editor.Camera;
    private BoardObject? SelectedObject => editor.Selection;
    internal InteractionMode Mode { get; private set; }
    internal Rect? Marquee { get; private set; }

    internal event Action<TextNoteObject>? EditNoteRequested;
    internal event Action<InitiativeTrackerObject>? EditInitiativeRequested;
    internal event Action<EnemyStatBlockObject>? EditEnemyRequested;
    internal event Action<StageObject>? EditStageRequested;
    internal event Action<ImageObject>? CropImageRequested;
    internal event Action<CounterObject, bool>? EditCounterRequested;

    internal ResizeHandle GetResizeCursor(Point point) => Mode switch
    {
        InteractionMode.Idle => BoardGeometry.HitTestResizeHandle(Camera, editor.SelectedObjects, point),
        InteractionMode.Resizing => _resizeHandle,
        _ => ResizeHandle.None
    };

    internal void Press(Point point, bool middleButton, int clickCount, bool extendSelection = false,
        bool moveStageOnly = false)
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
        bool scaleFromCorner = extendSelection && BoardGeometry.IsCorner(_resizeHandle);
        if (_resizeHandle == ResizeHandle.None || (extendSelection && !scaleFromCorner))
        {
            var hit = editor.HitTest(worldPoint);
            if (hit == null)
            {
                _marqueeStartScreen = point;
                _editStartPointer = worldPoint;
                _marqueeAdditive = extendSelection;
                Mode = InteractionMode.Marquee;
                return;
            }

            if (extendSelection)
            {
                editor.ToggleSelection(hit);
                return;
            }

            if (!editor.SelectedObjects.Contains(hit) || (moveStageOnly && hit is StageObject))
                editor.SelectAt(worldPoint);
            _resizeHandle = ResizeHandle.None;

            _pressedZone = HitTestWidget(hit, point, clickCount);
            if (_pressedZone != null)
            {
                _pressedWidget = hit;
                Mode = InteractionMode.WidgetPress;
                return;
            }

            if (hit is StageObject stage && !moveStageOnly && stage.HeaderBounds.Contains(worldPoint))
            {
                Mode = InteractionMode.Dragging;
                _editStartPointer = worldPoint;
                _groupStart = editor.BeginStageDrag(stage);
                return;
            }
        }

        if (editor.SelectedObjects.Count > 1 || (scaleFromCorner && SelectedObject is not StageObject))
        {
            Mode = _resizeHandle == ResizeHandle.None ? InteractionMode.Dragging : InteractionMode.Resizing;
            _editStartBounds = BoardGeometry.GetSelectionBounds(editor.SelectedObjects);
            _editStartPointer = worldPoint;
            _groupStart = editor.BeginSelectionTransform();
            return;
        }
        if (SelectedObject is not { } selected || selected is ImageObject { IsLocked: true })
            return;

        Mode = _resizeHandle == ResizeHandle.None ? InteractionMode.Dragging : InteractionMode.Resizing;
        _editStartIndex = editor.BringToFront(selected);
        _editStartBounds = selected.Bounds;
        _editStartPointer = worldPoint;
    }

    private WidgetHitZone? HitTestWidget(BoardObject obj, Point point, int clickCount)
    {
        Rect bounds = BoardGeometry.GetScreenBounds(Camera, obj);
        if (obj is CounterObject counter)
        {
            foreach (var action in CounterLayout.Actions)
            {
                var button = CounterLayout.ActionBounds(bounds, Camera.Zoom * counter.LayoutScale, action, counter.State.Mode);
                if (button.Contains(point))
                    return new WidgetHitZone(button, () => ActivateCounter(counter, action), BringToFront: false);
            }
        }

        if (obj is ImageObject { IsLocked: false } image && clickCount == 2)
            return new WidgetHitZone(bounds, () => CropImageRequested?.Invoke(image), BringToFront: false);

        if (obj is StageObject stage && clickCount == 2)
        {
            Rect header = BoardGeometry.GetScreenBounds(Camera, stage.HeaderBounds);
            if (header.Contains(point))
                return new WidgetHitZone(header, () => EditStageRequested?.Invoke(stage), BringToFront: false);
        }

        if (obj is EnemyStatBlockObject enemy)
        {
            Rect edit = EnemyStatBlockLayout.EditBounds(bounds, Camera.Zoom * enemy.LayoutScale);
            if (edit.Contains(point) || clickCount == 2)
                return new WidgetHitZone(edit.Contains(point) ? edit : bounds, () => EditEnemyRequested?.Invoke(enemy));
        }

        if (obj is DiceTrayObject tray)
        {
            double scale = Camera.Zoom * tray.LayoutScale;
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
                Rect button = InitiativeTrackerLayout.GetActionBounds(bounds, Camera.Zoom * tracker.LayoutScale, action);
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

    private void ActivateCounter(CounterObject counter, CounterAction action)
    {
        switch (action)
        {
            case CounterAction.Edit:
            case CounterAction.Value:
                EditCounterRequested?.Invoke(counter, action == CounterAction.Value);
                break;
            case CounterAction.Minus:
                editor.UpdateCounter(counter, counter.State.Change(increase: false));
                break;
            case CounterAction.Plus:
                editor.UpdateCounter(counter, counter.State.Change(increase: true));
                break;
            case CounterAction.Reset:
                editor.UpdateCounter(counter, counter.State.Reset());
                break;
        }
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
        if (_groupStart is { } group)
        {
            MoveGroup(group, Camera.ScreenToWorld(point) - _editStartPointer);
            return;
        }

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

            case InteractionMode.Marquee:
                var inside = new Point(Math.Clamp(point.X, 0, Camera.ViewportSize.Width),
                    Math.Clamp(point.Y, 0, Camera.ViewportSize.Height));
                Point world = Camera.ScreenToWorld(inside);
                Vector screenDelta = point - _marqueeStartScreen;
                Marquee = Math.Max(Math.Abs(screenDelta.X), Math.Abs(screenDelta.Y)) < 3
                    ? null
                    : new Rect(Math.Min(world.X, _editStartPointer.X), Math.Min(world.Y, _editStartPointer.Y),
                        Math.Abs(world.X - _editStartPointer.X), Math.Abs(world.Y - _editStartPointer.Y));
                break;
        }
    }

    private void MoveGroup(BoardEditor.ObjectTransform[] group, Vector delta)
    {
        if (Mode == InteractionMode.Dragging)
        {
            foreach (var item in group)
                BoardEditor.PreviewBounds(item.Object, new Rect(item.Bounds.Position + delta, item.Bounds.Size));
            return;
        }

        bool fromLeft = _resizeHandle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft;
        bool fromTop = _resizeHandle is ResizeHandle.TopLeft or ResizeHandle.TopRight;
        var anchor = new Point(fromLeft ? _editStartBounds.Right : _editStartBounds.Left,
            fromTop ? _editStartBounds.Bottom : _editStartBounds.Top);
        var diagonal = new Vector(fromLeft ? -_editStartBounds.Width : _editStartBounds.Width,
            fromTop ? -_editStartBounds.Height : _editStartBounds.Height);
        double minimum = group.Max(item => item.Object is StageObject
            ? Math.Min(1, Math.Max(StageObject.MinimumWidth / item.Bounds.Width, StageObject.MinimumHeight / item.Bounds.Height))
            : BoardObject.MinimumLayoutScale / item.Scale);
        double maximum = group.Min(item => item.Object is StageObject
            ? double.PositiveInfinity : BoardObject.MaximumLayoutScale / item.Scale);
        double factor = Math.Clamp(1 + (delta.X * diagonal.X + delta.Y * diagonal.Y)
            / (diagonal.X * diagonal.X + diagonal.Y * diagonal.Y), minimum, maximum);

        foreach (var item in group)
        {
            Rect original = item.Bounds;
            Rect bounds = factor == 1 ? original : new Rect(anchor + (original.Position - anchor) * factor,
                new Size(original.Width * factor, original.Height * factor));
            BoardEditor.PreviewBounds(item.Object, bounds);
            if (item.Object is not StageObject)
                item.Object.LayoutScale = Math.Clamp(item.Scale * factor, BoardObject.MinimumLayoutScale, BoardObject.MaximumLayoutScale);
        }
    }

    internal Action? Release(Point point)
    {
        Move(point);
        var zone = _pressedZone;
        var widget = _pressedWidget;
        var viewport = new Rect(Camera.ViewportSize);
        if (Mode == InteractionMode.Marquee)
            editor.SelectWithin(Marquee, _marqueeAdditive);
        EndGesture();

        if (zone == null || widget == null || !viewport.Contains(point) || !zone.Bounds.Contains(point)
            || editor.HitTest(Camera.ScreenToWorld(point)) != widget)
            return null;

        return () =>
        {
            if (zone.BringToFront && editor.Selection == widget)
            {
                int oldIndex = editor.BringToFront(widget);
                editor.CommitBoundsEdit(widget, widget.Bounds, oldIndex);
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
        _pressedWidget = null;
        Marquee = null;

        if (_groupStart is { } group)
        {
            _groupStart = null;
            editor.CommitSelectionTransform(group);
        }
        else if ((mode is InteractionMode.Dragging or InteractionMode.Resizing) && SelectedObject is { } selected)
            editor.CommitBoundsEdit(selected, _editStartBounds, _editStartIndex);
        else if (mode == InteractionMode.Panning)
            editor.NotifyCameraChanged();
    }

    internal void Zoom(Point point, double wheelDelta)
    {
        if (Mode is InteractionMode.WidgetPress or InteractionMode.Marquee)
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
            StageObject => (StageObject.MinimumWidth, StageObject.MinimumHeight),
            CounterObject => (CounterObject.MinimumWidth, CounterObject.MinimumHeight),
            _ => (MinimumObjectSize, MinimumObjectSize)
        };
        minimumWidth *= SelectedObject.LayoutScale;
        minimumHeight *= SelectedObject.LayoutScale;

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
        double minimumScale = Math.Min(1, MinimumObjectSize * image.LayoutScale / Math.Min(original.Width, original.Height));
        double scale = Math.Max(minimumScale, 1 + (delta.X * diagonal.X + delta.Y * diagonal.Y)
            / (diagonal.X * diagonal.X + diagonal.Y * diagonal.Y));
        var size = new Size(original.Width * scale, original.Height * scale);
        var position = new Point(fromLeft ? original.Right - size.Width : original.Left,
            fromTop ? original.Bottom - size.Height : original.Top);
        BoardEditor.PreviewBounds(image, new Rect(position, size));
    }
}
