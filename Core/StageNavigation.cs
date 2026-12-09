using System.Collections.Generic;
using Avalonia;

namespace GMStudio.Core;

internal sealed class StageNavigation(BoardEditor editor)
{
    private readonly HashSet<int> _pressed = [];
    private (int Number, Point Position, double Zoom)? _peek;

    internal bool IsPeeking => _peek.HasValue;
    internal (Point Position, double Zoom) PersistentView => _peek is { } previous
        ? (previous.Position, previous.Zoom) : (editor.Camera.Position, editor.Camera.Zoom);

    internal bool Press(int number, bool shift)
    {
        if (!shift && IsPeeking)
            return false;

        var stage = editor.FindStage(number);
        if (stage == null)
            return false;

        if (!_pressed.Add(number) || IsPeeking)
            return true;

        var camera = editor.Camera;
        if (shift)
            _peek = (number, camera.Position, camera.Zoom);

        camera.Fit(stage.Bounds, padding: 24);
        if (!shift)
            editor.NotifyCameraChanged();

        return true;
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
        editor.Camera.RestoreView(previous.Position, previous.Zoom);
        return true;
    }

    internal bool Reset()
    {
        _pressed.Clear();
        return EndPeek();
    }
}
