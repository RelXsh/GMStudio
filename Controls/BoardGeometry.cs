using System.Collections.Generic;
using Avalonia;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;

namespace GMStudio.Controls;

internal static class BoardGeometry
{
    internal static Rect GetScreenBounds(Camera2D camera, BoardObject obj) =>
        GetScreenBounds(camera, obj.Bounds);

    internal static Rect GetScreenBounds(Camera2D camera, Rect bounds)
    {
        return new Rect(
            camera.WorldToScreen(bounds.Position),
            new Size(
                bounds.Width * camera.Zoom,
                bounds.Height * camera.Zoom
            )
        );
    }

    internal static Rect GetSelectionBounds(IReadOnlyList<BoardObject> selection)
    {
        Rect bounds = selection[0].Bounds;
        for (int i = 1; i < selection.Count; i++)
            bounds = bounds.Union(selection[i].Bounds);
        return bounds;
    }

    internal static bool IsCorner(ResizeHandle handle) => handle is ResizeHandle.TopLeft or ResizeHandle.TopRight
        or ResizeHandle.BottomLeft or ResizeHandle.BottomRight;

    internal static Dictionary<ResizeHandle, Rect> GetResizeHandles(IReadOnlyList<BoardObject> selection, Rect bounds)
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

        if (selection.Count == 1 && selection[0] is ImageObject { IsLocked: true })
            handles.Clear();
        else if (selection.Count > 1 || selection[0] is ImageObject)
        {
            handles.Remove(ResizeHandle.Top);
            handles.Remove(ResizeHandle.Right);
            handles.Remove(ResizeHandle.Bottom);
            handles.Remove(ResizeHandle.Left);
        }

        return handles;
    }

    internal static ResizeHandle HitTestResizeHandle(Camera2D camera, IReadOnlyList<BoardObject> selection, Point point)
    {
        if (selection.Count == 0)
            return ResizeHandle.None;

        // Small objects at low zoom can have overlapping handle rectangles.
        var closest = ResizeHandle.None;
        double closestDistance = double.PositiveInfinity;
        Rect screenBounds = GetScreenBounds(camera, GetSelectionBounds(selection));
        foreach (var (handle, bounds) in GetResizeHandles(selection, screenBounds))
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
}
