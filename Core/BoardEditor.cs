using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using GMStudio.Models;
using GMStudio.Models.Board;

namespace GMStudio.Core;

internal sealed class BoardEditor
{
    private sealed record BoardEdit(Action Undo, Action Redo);

    private readonly BoardScene _scene = new();
    private readonly Stack<BoardEdit> _undoHistory = new();
    private readonly Stack<BoardEdit> _redoHistory = new();

    internal BoardEditor(bool includeDemoObjects = false)
    {
        if (!includeDemoObjects)
            return;

        _scene.Objects.Add(new RectangleObject { Position = new Point(-250, -100), Size = new Size(200, 150) });
        _scene.Objects.Add(new RectangleObject { Position = new Point(100, 50), Size = new Size(250, 180) });
    }

    internal Camera2D Camera { get; } = new();
    internal IReadOnlyList<BoardObject> Objects => _scene.Objects;
    internal BoardObject? Selection { get; private set; }
    internal event EventHandler? SelectionChanged;
    internal event EventHandler? DocumentChanged;

    internal (object? Edit, Point Position, double Zoom) DocumentState =>
        (_undoHistory.TryPeek(out var edit) ? edit : null, Camera.Position, Camera.Zoom);

    internal BoardDocument CaptureDocument() => BoardDocument.Capture(_scene.Objects, Camera);

    internal void ReplaceDocument(BoardDocument document)
    {
        var objects = document.CreateObjects();
        _scene.Objects.Clear();
        _scene.Objects.AddRange(objects);
        Camera.RestoreView(new Point(document.Camera.X, document.Camera.Y), document.Camera.Zoom);
        _undoHistory.Clear();
        _redoHistory.Clear();
        Select(null);
    }

    internal BoardObject? HitTest(Point worldPoint) => _scene.HitTest(worldPoint);

    internal void SelectAt(Point worldPoint) => Select(HitTest(worldPoint));

    private void Select(BoardObject? obj)
    {
        if (Selection == obj)
            return;

        Selection = obj;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void AddObject(BoardObject obj, Point center)
    {
        obj.Position = center - new Vector(obj.Size.Width / 2, obj.Size.Height / 2);
        int index = _scene.Objects.Count;
        InsertObject(obj, index);
        RecordEdit(new BoardEdit(() => RemoveObject(obj), () => InsertObject(obj, index)));
    }

    internal bool DeleteSelection()
    {
        if (Selection is not { } obj)
            return false;

        int index = _scene.Objects.IndexOf(obj);
        RemoveObject(obj);
        RecordEdit(new BoardEdit(() => InsertObject(obj, index), () => RemoveObject(obj)));
        return true;
    }

    internal void EditInitiative(InitiativeTrackerObject tracker, InitiativeState state)
    {
        if (!_scene.Objects.Contains(tracker))
            return;

        var before = tracker.State;
        if (before.ActiveId == state.ActiveId && before.Entries.SequenceEqual(state.Entries))
            return;

        tracker.State = state;
        RecordEdit(new BoardEdit(() => tracker.State = before, () => tracker.State = state));
    }

    internal void EditNote(TextNoteObject note, string text)
    {
        if (!_scene.Objects.Contains(note) || note.Text == text)
            return;

        string before = note.Text;
        note.Text = text;
        RecordEdit(new BoardEdit(() => note.Text = before, () => note.Text = text));
    }

    internal void EditEnemy(EnemyStatBlockObject enemy, EnemyStats state)
    {
        if (!_scene.Objects.Contains(enemy))
            return;

        var before = enemy.State;
        if (before.Name == state.Name && before.Portrait == state.Portrait
            && before.Properties.SequenceEqual(state.Properties))
            return;

        enemy.State = state;
        RecordEdit(new BoardEdit(() => enemy.State = before, () => enemy.State = state));
    }

    internal void ToggleImageLock(ImageObject image)
    {
        if (!_scene.Objects.Contains(image))
            return;

        bool before = image.IsLocked;
        image.IsLocked = !before;
        RecordEdit(new BoardEdit(() => image.IsLocked = before, () => image.IsLocked = !before));
    }

    internal int BringToFront(BoardObject obj)
    {
        int previousIndex = _scene.Objects.IndexOf(obj);
        MoveObject(obj, _scene.Objects.Count - 1);
        return previousIndex;
    }

    internal static void PreviewBounds(BoardObject obj, Rect bounds)
    {
        obj.Position = bounds.Position;
        obj.Size = bounds.Size;
    }

    internal void CommitBoundsEdit(BoardObject obj, Rect before, int previousIndex)
    {
        Rect after = obj.Bounds;
        int currentIndex = _scene.Objects.IndexOf(obj);
        if (before == after && previousIndex == currentIndex)
            return;

        RecordEdit(new BoardEdit(
            () => ApplyObjectEdit(obj, before, previousIndex),
            () => ApplyObjectEdit(obj, after, currentIndex)));
    }

    internal bool Undo() => ApplyHistory(_undoHistory, _redoHistory, undo: true);
    internal bool Redo() => ApplyHistory(_redoHistory, _undoHistory, undo: false);
    internal void NotifyCameraChanged() => DocumentChanged?.Invoke(this, EventArgs.Empty);

    private void ApplyObjectEdit(BoardObject obj, Rect bounds, int index)
    {
        PreviewBounds(obj, bounds);
        MoveObject(obj, index);
    }

    private void MoveObject(BoardObject obj, int index)
    {
        int previousIndex = _scene.Objects.IndexOf(obj);
        if (previousIndex == index)
            return;

        _scene.Objects.RemoveAt(previousIndex);
        _scene.Objects.Insert(index, obj);
    }

    private void InsertObject(BoardObject obj, int index)
    {
        _scene.Objects.Insert(index, obj);
        Select(obj);
    }

    private void RemoveObject(BoardObject obj)
    {
        _scene.Objects.Remove(obj);
        if (Selection == obj)
            Select(null);
    }

    private void RecordEdit(BoardEdit edit)
    {
        _undoHistory.Push(edit);
        _redoHistory.Clear();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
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
        return true;
    }
}
