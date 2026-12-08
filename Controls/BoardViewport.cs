using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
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
    private Vector _dragOffset;
    private ResizeHandle _resizeHandle;
    private Rect _resizeStartBounds;
    private Point _resizeStartPointer;

    private const double MinimumObjectSize = 24;
    private static readonly Cursor HorizontalResizeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor VerticalResizeCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor NorthwestResizeCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor NortheastResizeCursor = new(StandardCursorType.TopRightCorner);

    private Point _lastPointer;

    private static readonly IBrush BackgroundBrush =
        new SolidColorBrush(Color.Parse("#18181B"));

    private static readonly IBrush GridBrush =
        new SolidColorBrush(Color.Parse("#52525B"));

    public BoardViewport()
    {
        ClipToBounds = true;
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

        return new()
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
    }

    private void DrawObjects(DrawingContext context)
    {
        foreach (var obj in _scene.Objects)
        {
            context.DrawRectangle(Brushes.SlateBlue, null, GetScreenBounds(obj));
        }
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

        Vector delta = worldPoint - _resizeStartPointer;
        double left = _resizeStartBounds.Left;
        double right = _resizeStartBounds.Right;
        double top = _resizeStartBounds.Top;
        double bottom = _resizeStartBounds.Bottom;

        if (_resizeHandle is ResizeHandle.TopLeft or ResizeHandle.Left or ResizeHandle.BottomLeft)
            left = Math.Min(left + delta.X, right - MinimumObjectSize);
        if (_resizeHandle is ResizeHandle.TopRight or ResizeHandle.Right or ResizeHandle.BottomRight)
            right = Math.Max(right + delta.X, left + MinimumObjectSize);
        if (_resizeHandle is ResizeHandle.TopLeft or ResizeHandle.Top or ResizeHandle.TopRight)
            top = Math.Min(top + delta.Y, bottom - MinimumObjectSize);
        if (_resizeHandle is ResizeHandle.BottomLeft or ResizeHandle.Bottom or ResizeHandle.BottomRight)
            bottom = Math.Max(bottom + delta.Y, top + MinimumObjectSize);

        _selectedObject.Position = new Point(left, top);
        _selectedObject.Size = new Size(right - left, bottom - top);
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
                Point worldPoint = _camera.ScreenToWorld(point.Position);
                _resizeHandle = HitTestResizeHandle(point.Position);
                if (_resizeHandle != ResizeHandle.None && _selectedObject is { } selected)
                {
                    _resizeStartBounds = selected.Bounds;
                    _resizeStartPointer = worldPoint;
                    _mode = InteractionMode.Resizing;
                    SetResizeCursor(_resizeHandle);
                }
                else
                {
                    _selectedObject = _scene.HitTest(worldPoint);
                    if (_selectedObject != null)
                    {
                        _mode = InteractionMode.Dragging;
                        _dragOffset = worldPoint - _selectedObject.Position;
                    }

                    SetResizeCursor(ResizeHandle.None);
                }

                InvalidateVisual();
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
                    _selectedObject.Position = _camera.ScreenToWorld(current) - _dragOffset;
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

    private void EndInteraction()
    {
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
        if (_mode == InteractionMode.Idle)
            SetResizeCursor(HitTestResizeHandle(current));

        InvalidateVisual();
        e.Handled = true;
    }
}
