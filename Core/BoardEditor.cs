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
    private BoardObject[] _selection = [];

    internal sealed record ObjectTransform(BoardObject Object, Rect Bounds, double Scale, int Index);

    internal BoardEditor(bool includeDemoObjects = false)
    {
        if (!includeDemoObjects)
            return;

        _scene.Objects.Add(new RectangleObject { Position = new Point(-250, -100), Size = new Size(200, 150) });
        _scene.Objects.Add(new RectangleObject { Position = new Point(100, 50), Size = new Size(250, 180) });
    }

    internal Camera2D Camera { get; } = new();
    internal IReadOnlyList<BoardObject> Objects => _scene.Objects;
    internal BoardObject? Selection => _selection.Length == 1 ? _selection[0] : null;
    internal IReadOnlyList<BoardObject> SelectedObjects => _selection;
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
        SetSelection(obj == null ? [] : [obj]);
    }

    private void SetSelection(BoardObject[] objects)
    {
        if (_selection.SequenceEqual(objects))
            return;

        _selection = objects;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ToggleSelection(BoardObject obj)
    {
        if (obj is ImageObject { IsLocked: true })
            return;

        SetSelection(_selection.Contains(obj)
            ? _selection.Where(selected => selected != obj).ToArray()
            : [.. _selection.Where(IsGroupMember), obj]);
    }

    internal void SelectWithin(Rect? area, bool additive)
    {
        var matches = area is { } bounds
            ? _scene.Objects.Where(obj => IsGroupMember(obj) && bounds.Intersects(obj.Bounds)).ToArray()
            : [];
        if (additive && matches.Length == 0)
            return;

        SetSelection(additive ? _selection.Where(IsGroupMember).Union(matches).ToArray() : matches);
    }

    private static bool IsGroupMember(BoardObject obj) => obj is not ImageObject { IsLocked: true };

    internal void AddObject(BoardObject obj, Point center)
    {
        obj.Position = center - new Vector(obj.Size.Width / 2, obj.Size.Height / 2);
        int index = _scene.Objects.Count;
        InsertObject(obj, index);
        RecordEdit(new BoardEdit(() => RemoveObject(obj), () => InsertObject(obj, index)));
    }

    internal bool DeleteSelection()
    {
        if (_selection.Length == 0)
            return false;

        var deleted = CaptureTransforms(_selection);
        void RemoveSelected()
        {
            foreach (var item in deleted)
                _scene.Objects.Remove(item.Object);
            SetSelection(_selection.Where(obj => !deleted.Any(item => item.Object == obj)).ToArray());
        }

        RemoveSelected();
        RecordEdit(new BoardEdit(() =>
        {
            foreach (var item in deleted)
                _scene.Objects.Insert(item.Index, item.Object);
            SetSelection(deleted.Select(item => item.Object).ToArray());
        }, RemoveSelected));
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

    internal ObjectTransform[] BeginSelectionTransform()
    {
        var before = CaptureTransforms(_selection);
        foreach (var item in before)
            _scene.Objects.Remove(item.Object);
        _scene.Objects.AddRange(before.Select(item => item.Object));
        return before;
    }

    internal void CommitSelectionTransform(ObjectTransform[] before)
    {
        var after = CaptureTransforms(before.Select(item => item.Object));
        if (!before.SequenceEqual(after))
            RecordEdit(new BoardEdit(() => ApplyTransforms(before), () => ApplyTransforms(after)));
    }

    private ObjectTransform[] CaptureTransforms(IEnumerable<BoardObject> objects)
    {
        var set = objects.ToHashSet();
        return _scene.Objects.Select((obj, index) => (obj, index))
            .Where(item => set.Contains(item.obj))
            .Select(item => new ObjectTransform(item.obj, item.obj.Bounds, item.obj.LayoutScale, item.index))
            .ToArray();
    }

    private void ApplyTransforms(ObjectTransform[] transforms)
    {
        foreach (var item in transforms)
            _scene.Objects.Remove(item.Object);
        foreach (var item in transforms)
        {
            PreviewBounds(item.Object, item.Bounds);
            item.Object.LayoutScale = item.Scale;
            _scene.Objects.Insert(item.Index, item.Object);
        }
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
        if (_selection.Contains(obj))
            SetSelection(_selection.Where(selected => selected != obj).ToArray());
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
