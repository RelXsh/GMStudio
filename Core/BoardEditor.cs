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

    internal BoardDocument CaptureSelection()
    {
        var selected = _selection.ToHashSet();
        return BoardDocument.Capture(_scene.Objects.Where(selected.Contains), Camera);
    }

    internal void DuplicateSelection() => InsertCopies(CaptureSelection(), centerInView: false);

    internal void PasteWidgets(BoardDocument copiedWidgets) => InsertCopies(copiedWidgets, centerInView: true);

    private void InsertCopies(BoardDocument snapshot, bool centerInView)
    {
        var copies = snapshot.CreateObjects(assignNewIds: true);
        if (copies.Count == 0)
            return;

        var hotkeys = _scene.Objects.OfType<StageObject>().Select(stage => stage.Style.Hotkey).ToHashSet();
        foreach (var stage in copies.OfType<StageObject>())
        {
            if (stage.Style.Hotkey is int number && !hotkeys.Add(number))
                stage.Style = stage.Style with { Hotkey = null };
        }

        var step = new Vector(24, 24) / Camera.Zoom;
        Vector offset = step;
        if (centerInView)
        {
            Rect bounds = copies.Aggregate(copies[0].Bounds, (area, copy) => area.Union(copy.Bounds));
            offset = Camera.Position - bounds.Center;
        }

        var occupied = _scene.Objects.Select(obj => obj.Position).ToHashSet();
        while (occupied.Contains(copies[0].Position + offset))
            offset += step;
        foreach (var copy in copies)
            copy.Position += offset;

        var previousSelection = _selection;
        int insertionIndex = _scene.Objects.Count;
        void Insert()
        {
            _scene.Objects.InsertRange(insertionIndex, copies);
            SetSelection(copies.ToArray());
        }

        Insert();
        RecordEdit(new BoardEdit(() =>
        {
            foreach (var copy in copies)
                _scene.Objects.Remove(copy);
            SetSelection(previousSelection);
        }, Insert));
    }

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

    internal BoardObject? HitTest(Point worldPoint) => _scene.HitTest(worldPoint, 4 / Camera.Zoom);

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
            ? _scene.Objects.Where(obj => IsGroupMember(obj) && (obj is StageObject
                ? bounds.Contains(obj.Bounds) : bounds.Intersects(obj.Bounds))).ToArray()
            : [];
        if (additive && matches.Length == 0)
            return;

        SetSelection(additive ? _selection.Where(IsGroupMember).Union(matches).ToArray() : matches);
    }

    private static bool IsGroupMember(BoardObject obj) => obj is not ImageObject { IsLocked: true };

    internal void AddObject(BoardObject obj, Point center)
    {
        if (obj is StageObject stage && stage.Style.Hotkey is int number && !IsStageHotkeyAvailable(number, stage))
            stage.Style = stage.Style with { Hotkey = null };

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

    internal StageObject? FindStage(int number) =>
        _scene.Objects.OfType<StageObject>().FirstOrDefault(stage => stage.Style.Hotkey == number);

    internal bool IsStageHotkeyAvailable(int number, StageObject? stage) =>
        number is >= 1 and <= 9 && (FindStage(number) is not { } assigned || assigned == stage);

    internal void EditStage(StageObject stage, StageStyle style)
    {
        if (!_scene.Objects.Contains(stage) || stage.Style == style
            || (style.Hotkey is int number && !IsStageHotkeyAvailable(number, stage)))
            return;

        var before = stage.Style;
        stage.Style = style;
        RecordEdit(new BoardEdit(() => stage.Style = before, () => stage.Style = style));
    }

    internal ObjectTransform[] BeginStageDrag(StageObject stage) =>
        CaptureTransforms(_selection.Concat(_scene.Objects.Where(obj => stage.Bounds.Contains(obj.Bounds))));

    internal void ToggleImageLock(ImageObject image)
    {
        if (!_scene.Objects.Contains(image))
            return;

        bool before = image.IsLocked;
        image.IsLocked = !before;
        RecordEdit(new BoardEdit(() => image.IsLocked = before, () => image.IsLocked = !before));
    }

    internal void CropImage(ImageObject image, ImageCrop crop)
    {
        var before = image.VisiblePixels;
        if (!_scene.Objects.Contains(image) || image.IsLocked || !crop.Fits(image.Bitmap.PixelSize) || crop == before)
            return;

        ImageCrop? beforeCrop = image.Crop;
        Size beforeSize = image.Size;
        double scale = Math.Min(beforeSize.Width / before.Width, beforeSize.Height / before.Height);
        var afterSize = image.IsMini ? beforeSize : new Size(crop.Width * scale, crop.Height * scale);
        image.SetCrop(crop, afterSize);
        RecordEdit(new BoardEdit(() => image.SetCrop(beforeCrop, beforeSize), () => image.SetCrop(crop, afterSize)));
    }

    internal void UpdateCounter(CounterObject counter, CounterState state)
    {
        var before = counter.State;
        if (before == state || !_scene.Objects.Contains(counter) || !state.IsValid())
            return;

        counter.State = state;
        RecordEdit(new BoardEdit(() => counter.State = before, () => counter.State = state));
    }

    internal void UpdateAudio(AudioObject audio, AudioSettings settings)
    {
        var before = audio.Settings;
        if (before == settings || !_scene.Objects.Contains(audio) || !settings.IsValid())
            return;

        audio.Settings = settings;
        RecordEdit(new BoardEdit(() => audio.Settings = before, () => audio.Settings = settings));
    }

    internal int BringToFront(BoardObject obj)
    {
        int previousIndex = _scene.Objects.IndexOf(obj);
        if (obj is not StageObject)
            MoveObject(obj, _scene.Objects.Count - 1);
        return previousIndex;
    }

    internal ObjectTransform[] BeginSelectionTransform()
    {
        var before = CaptureTransforms(_selection);
        var regular = before.Select(item => item.Object).Where(obj => obj is not StageObject).ToArray();
        foreach (var obj in regular)
            _scene.Objects.Remove(obj);
        _scene.Objects.AddRange(regular);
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
