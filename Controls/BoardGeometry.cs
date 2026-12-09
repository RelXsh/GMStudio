using System.Collections.Generic;
using Avalonia;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;

namespace GMStudio.Controls;

internal static class BoardGeometry
{
    internal static Rect GetScreenBounds(Camera2D camera, BoardObject obj)
    {
        return new Rect(
            camera.WorldToScreen(obj.Position),
            new Size(
                obj.Size.Width * camera.Zoom,
                obj.Size.Height * camera.Zoom
            )
        );
    }

    internal static Dictionary<ResizeHandle, Rect> GetResizeHandles(BoardObject obj, Rect bounds)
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

        if (obj is ImageObject image)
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

    internal static ResizeHandle HitTestResizeHandle(Camera2D camera, BoardObject? selected, Point point)
    {
        if (selected == null)
            return ResizeHandle.None;

        // Small objects at low zoom can have overlapping handle rectangles.
        var closest = ResizeHandle.None;
        double closestDistance = double.PositiveInfinity;
        foreach (var (handle, bounds) in GetResizeHandles(selected, GetScreenBounds(camera, selected)))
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
