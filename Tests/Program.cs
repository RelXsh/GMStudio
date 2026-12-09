using System;
using Avalonia;
using GMStudio.Controls;
using GMStudio.Core;
using GMStudio.Models;

CheckGestureAndSavedState();
CheckDeletionAndHistoryBranch();
CheckWidgetEditsAndDocumentReplacement();
CheckWidgetHitZones();
CheckResizeCaptureLoss();
Console.WriteLine("All BoardEditor and BoardInteraction checks passed.");

static void CheckGestureAndSavedState()
{
    var editor = new BoardEditor();
    var first = new RectangleObject();
    var second = new RectangleObject();
    editor.AddObject(first, new Point(0, 0));
    editor.AddObject(second, new Point(100, 0));
    var saved = editor.DocumentState;
    editor.SelectAt(new Point(-75, 0));
    Require(editor.Selection == first, "Pick the exposed part of the lower object.");

    Rect start = first.Bounds;
    int previousIndex = editor.BringToFront(first);
    BoardEditor.PreviewBounds(first, new Rect(new Point(10, 20), start.Size));
    Rect end = new(new Point(30, 40), start.Size);
    BoardEditor.PreviewBounds(first, end);
    editor.CommitBoundsEdit(first, start, previousIndex);
    Require(editor.Objects[1] == first && editor.DocumentState != saved, "A gesture raises and edits the object.");
    Require(editor.Undo() && first.Bounds == start && editor.Objects[0] == first && editor.DocumentState == saved,
        "One undo restores bounds, stacking, and the saved-state marker.");
    Require(editor.Redo() && first.Bounds == end && editor.Objects[1] == first,
        "Redo restores bounds and stacking together.");
    Require(editor.Undo(), "Undo the gesture again.");
    editor.CommitBoundsEdit(first, first.Bounds, previousIndex);
    Require(editor.Redo(), "A gesture with no bounds or stacking changes preserves redo.");

    var beforePan = editor.DocumentState;
    editor.Camera.Pan(new Vector(10, 20));
    editor.NotifyCameraChanged();
    Require(editor.DocumentState != beforePan, "Camera changes affect the saved-state marker.");
    Require(editor.Undo() && first.Bounds == start, "Panning adds no undo entry.");
}

static void CheckDeletionAndHistoryBranch()
{
    var editor = new BoardEditor();
    var first = new RectangleObject();
    var second = new RectangleObject();
    editor.AddObject(first, new Point(0, 0));
    editor.AddObject(second, new Point(100, 0));
    editor.SelectAt(new Point(-75, 0));
    Require(editor.DeleteSelection() && editor.Selection == null && editor.Objects.Count == 1, "Delete clears selection.");
    Require(editor.Undo() && editor.Objects[0] == first && editor.Selection == first,
        "Undo delete restores the same object at its original index.");
    Require(editor.Redo() && editor.Objects[0] == second, "Redo removes the restored object.");
    Require(editor.Undo(), "Undo delete before branching.");
    var newObject = new RectangleObject();
    editor.AddObject(newObject, new Point(0, 0));
    Require(!editor.Redo() && editor.Objects[2] == newObject, "A new edit clears the redo branch.");
}

static void CheckWidgetEditsAndDocumentReplacement()
{
    var editor = new BoardEditor();
    var note = new TextNoteObject { Text = "Before" };
    editor.AddObject(note, new Point(0, 0));
    editor.EditNote(note, "After");
    Require(editor.Undo() && note.Text == "Before", "Undo restores the note text.");
    Require(editor.Redo() && note.Text == "After", "Redo restores the edited note text.");
    var entry = new InitiativeEntry(Guid.NewGuid(), "Scout", 10);
    var tracker = new InitiativeTrackerObject { State = new InitiativeState([entry], null) };
    editor.AddObject(tracker, new Point(0, 0));
    editor.EditInitiative(tracker, tracker.State.Step());
    Require(tracker.State.ActiveId == entry.Id && editor.Undo() && tracker.State.ActiveId == null,
        "Tracker state changes are undoable.");
    var document = editor.CaptureDocument();
    editor.ReplaceDocument(document);
    Require(editor.Selection == null && !editor.Undo() && !editor.Redo(), "Opening a board starts fresh history.");
    Require(editor.Objects[0] is TextNoteObject restored && restored.Id == note.Id && restored.Text == "After",
        "Opening a snapshot restores widget content and identity.");
}

static void CheckWidgetHitZones()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var interaction = new BoardInteraction(editor);
    var entry = new InitiativeEntry(Guid.NewGuid(), "Scout", 10);
    var tracker = new InitiativeTrackerObject { State = new InitiativeState([entry], null) };
    editor.AddObject(tracker, new Point(0, 0));
    Rect bounds = tracker.Bounds;
    var step = new Point(250, 227);
    var sort = new Point(335, 227);

    interaction.Press(step, middleButton: false, clickCount: 1);
    Require(interaction.Mode == InteractionMode.WidgetPress && tracker.State.ActiveId == null,
        "Step waits for release and starts a widget press.");
    interaction.Move(sort);
    Require(interaction.Release(sort) == null && tracker.Bounds == bounds && tracker.State.ActiveId == null,
        "Dragging to another button cancels activation without moving the tracker.");
    interaction.Press(step, middleButton: false, clickCount: 1);
    interaction.EndGesture();
    Require(tracker.State.ActiveId == null, "Capture loss cancels a widget press.");
    interaction.Press(step, middleButton: false, clickCount: 1);
    var activate = interaction.Release(step);
    Require(activate != null && interaction.Mode == InteractionMode.Idle, "Release inside queues one action.");
    activate?.Invoke();
    Require(tracker.State.ActiveId == entry.Id && tracker.Bounds == bounds, "Step activates without moving the tracker.");
    Require(editor.Undo() && tracker.State.ActiveId == null, "Undo reverses the tracker action.");

    var cover = new RectangleObject();
    editor.AddObject(cover, editor.Camera.ScreenToWorld(step));
    interaction.Press(step, middleButton: false, clickCount: 1);
    Require(interaction.Mode == InteractionMode.Dragging && editor.Selection == cover,
        "A covered tracker button must not receive the click.");
    Require(interaction.Release(step) == null && tracker.State.ActiveId == null, "No click-through to covered widgets.");

    var note = new TextNoteObject();
    editor.AddObject(note, new Point(200, 150));
    Point noteCenter = editor.Camera.WorldToScreen(note.Bounds.Center);
    TextNoteObject? requested = null;
    interaction.EditNoteRequested += obj => requested = obj;
    interaction.Press(noteCenter, middleButton: false, clickCount: 2);
    var edit = interaction.Release(noteCenter);
    Require(requested == null && edit != null, "A note double-click requests edit on release.");
    edit?.Invoke();
    Require(requested == note, "The note edit request targets the clicked note.");
}

static void CheckResizeCaptureLoss()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var interaction = new BoardInteraction(editor);
    var rectangle = new RectangleObject();
    editor.AddObject(rectangle, new Point(0, 0));
    Rect start = rectangle.Bounds;
    var handle = editor.Camera.WorldToScreen(start.TopLeft);
    interaction.Press(handle, middleButton: false, clickCount: 1);
    interaction.Move(handle - new Vector(30, 20));
    interaction.EndGesture();
    interaction.EndGesture();
    Require(rectangle.Bounds.BottomRight == start.BottomRight && rectangle.Size == new Size(230, 170),
        "Resize keeps the opposite anchor fixed.");
    Require(editor.Undo() && rectangle.Bounds == start, "Capture loss commits the resize once.");
    Require(editor.Undo() && editor.Objects.Count == 0, "The next undo is object creation.");
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
