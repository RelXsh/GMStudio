using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using GMStudio.Models;

namespace GMStudio.Core;

internal sealed class StageNavigation(BoardEditor editor)
{
    internal static readonly TimeSpan TransitionDuration = TimeSpan.FromMilliseconds(180);

    private readonly HashSet<int> _pressed = [];
    private (int Number, Point Position, double Zoom)? _peek;
    private CameraTransition? _transition;

    private sealed record CameraTransition(Point Start, double StartZoom, Point Target, double TargetZoom)
    {
        internal TimeSpan Elapsed { get; set; }
    }

    internal bool IsPeeking => _peek.HasValue;
    internal bool IsTransitioning => _transition != null;
    internal (Point Position, double Zoom) PersistentView => _peek is { } previous
        ? (previous.Position, previous.Zoom)
        : _transition is { } transition ? (transition.Target, transition.TargetZoom)
            : (editor.Camera.Position, editor.Camera.Zoom);

    internal bool Press(int number, bool shift)
    {
        Rect bounds;
        if (number == 0)
        {
            if (shift || !TryGetBoardBounds(out bounds))
                return false;
        }
        else
        {
            var stage = editor.FindStage(number);
            if (stage == null)
                return false;
            bounds = stage.Bounds;
        }

        if (!_pressed.Add(number) || IsPeeking)
            return true;

        if (shift)
            _peek = (number, editor.Camera.Position, editor.Camera.Zoom);

        StartTransition(bounds);
        return true;
    }

    internal bool JumpTo(StageObject stage)
    {
        if (IsPeeking || !editor.Objects.Contains(stage))
            return false;

        StartTransition(stage.Bounds);
        return true;
    }

    internal bool FitBoard()
    {
        if (IsPeeking || !TryGetBoardBounds(out var bounds))
            return false;

        StartTransition(bounds);
        return true;
    }

    private bool TryGetBoardBounds(out Rect bounds)
    {
        bounds = default;
        if (editor.Objects.Count == 0)
            return false;

        bounds = editor.Objects[0].Bounds;
        for (int i = 1; i < editor.Objects.Count; i++)
            bounds = bounds.Union(editor.Objects[i].Bounds);

        return true;
    }

    private void StartTransition(Rect bounds)
    {
        var (position, zoom) = editor.Camera.GetFitView(bounds, padding: 24);
        StartTransition(position, zoom);
    }

    internal bool Center(Point point)
    {
        if (IsPeeking)
            return false;
        StartTransition(point, editor.Camera.Zoom);
        return true;
    }

    private void StartTransition(Point position, double zoom)
    {
        var camera = editor.Camera;
        _transition = camera.Position == position && camera.Zoom == zoom
            ? null : new CameraTransition(camera.Position, camera.Zoom, position, zoom);
        if (!IsPeeking)
            editor.NotifyCameraChanged();
    }

    internal void Advance(TimeSpan elapsed)
    {
        if (_transition is not { } transition)
            return;

        transition.Elapsed += elapsed;
        if (transition.Elapsed >= TransitionDuration)
        {
            editor.Camera.RestoreView(transition.Target, transition.TargetZoom);
            _transition = null;
            return;
        }

        double t = transition.Elapsed.TotalMilliseconds / TransitionDuration.TotalMilliseconds;
        double eased = t * t * (3 - 2 * t);
        var position = transition.Start + (transition.Target - transition.Start) * eased;
        double zoom = transition.StartZoom * Math.Pow(transition.TargetZoom / transition.StartZoom, eased);
        editor.Camera.RestoreView(position, zoom);
    }

    internal void InterruptTransition()
    {
        if (_transition == null || IsPeeking)
            return;

        _transition = null;
        editor.NotifyCameraChanged();
    }

    internal bool Release(int number)
    {
        _pressed.Remove(number);
        return _peek?.Number == number && EndPeek();
    }

    internal bool EndPeek()
    {
        if (_peek is not { } previous)
            return false;

        _peek = null;
        _transition = null;
        editor.Camera.RestoreView(previous.Position, previous.Zoom);
        return true;
    }

    internal bool Reset()
    {
        _pressed.Clear();
        return EndPeek();
    }
}
