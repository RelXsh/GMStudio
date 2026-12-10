using System;
using System.IO;
using System.Linq;
using Avalonia;
using GMStudio.Controls;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;

CheckGestureAndSavedState();
CheckDeletionAndHistoryBranch();
CheckWidgetEditsAndDocumentReplacement();
CheckWidgetHitZones();
CheckResizeCaptureLoss();
await CheckDiceTray();
CheckEnemyStatBlock();
CheckMarkdownNotes();
await CheckGroupTransforms();
CheckWidgetClipboard();
await CheckStages();
await CheckLegacyBoards();
CheckImageCropGeometry();
await CheckCounters();
CheckPeekWidgetControls();
await CheckAudio();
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

static async System.Threading.Tasks.Task CheckDiceTray()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var interaction = new BoardInteraction(editor);
    var tray = new DiceTrayObject();
    editor.AddObject(tray, new Point(0, 0));
    var saved = editor.DocumentState;
    Rect bounds = BoardGeometry.GetScreenBounds(editor.Camera, tray);

    void Click(Rect button)
    {
        interaction.Press(button.Center, middleButton: false, clickCount: 1);
        Require(interaction.Mode == InteractionMode.WidgetPress, "Dice buttons must not begin dragging.");
        interaction.Release(button.Center)?.Invoke();
    }

    int[] dice = DiceTrayObject.Dice.ToArray();
    for (int index = 0; index < dice.Length; index++)
    {
        Click(DiceTrayLayout.DieBounds(bounds, 1, index));
        Require(tray.SelectedDie == dice[index], "Each dice button sets the roll type.");
        for (int count = 1; count <= 4; count++)
        {
            Click(DiceTrayLayout.RollBounds(bounds, 1, count));
            int sides = dice[index];
            Require(tray.LastRoll is { } roll && roll.Sides == sides && roll.Values.Length == count
                && roll.Values.All(value => value >= 1 && value <= sides), "Rolls match the chosen quantity and die.");
        }
    }

    var priorRoll = tray.LastRoll;
    interaction.Press(DiceTrayLayout.RollBounds(bounds, 1, 4).Center, middleButton: false, clickCount: 1);
    interaction.Release(DiceTrayLayout.RollBounds(bounds, 1, 3).Center)?.Invoke();
    Require(tray.LastRoll == priorRoll && editor.DocumentState == saved
        && BoardGeometry.GetScreenBounds(editor.Camera, tray) == bounds,
        "Cancelled rolls preserve the result, and rolls do not edit the board or drag the tray.");

    string path = Path.Combine(Path.GetTempPath(), $"gmstudio-dice-{Guid.NewGuid():N}.gmboard");
    try
    {
        await editor.CaptureDocument().WriteAsync(path);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.Objects[0] is DiceTrayObject restored && restored.Id == tray.Id && restored.Bounds == tray.Bounds
            && restored.LastRoll == null && restored.SelectedDie == 20,
            "The dice tray survives a file round-trip and begins a fresh roll session.");
    }
    finally
    {
        File.Delete(path);
    }
}

static void CheckEnemyStatBlock()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var interaction = new BoardInteraction(editor);
    var hp = new EnemyProperty("HP", "8/12");
    var trait = new EnemyProperty("Trait", "Bloodied");
    var enemy = new EnemyStatBlockObject { State = new EnemyStats("Goblin", null, [hp, trait]) };
    editor.AddObject(enemy, new Point(0, 0));
    Rect bounds = enemy.Bounds;
    EnemyStatBlockObject? requested = null;
    interaction.EditEnemyRequested += target => requested = target;
    var button = EnemyStatBlockLayout.EditBounds(BoardGeometry.GetScreenBounds(editor.Camera, enemy), 1).Center;
    interaction.Press(button, middleButton: false, clickCount: 1);
    Require(interaction.Mode == InteractionMode.WidgetPress && requested == null, "Edit does not begin a drag.");
    interaction.Release(button)?.Invoke();
    Require(requested == enemy && enemy.Bounds == bounds, "Edit targets the clicked stat block.");

    editor.EditEnemy(enemy, new EnemyStats("Goblin scout", null, [trait, hp with { Value = "3 HP left" }]));
    Require(enemy.State.Name == "Goblin scout" && enemy.State.Properties[0] == trait,
        "Editing preserves properties in the new order.");
    Require(editor.Undo() && enemy.State.Name == "Goblin" && enemy.State.Properties[0] == hp,
        "One undo restores the name and original properties.");
    Require(editor.Redo() && enemy.State.Properties[1].Value == "3 HP left", "Redo restores free-form property values.");
    editor.ReplaceDocument(editor.CaptureDocument());
    Require(editor.Objects[0] is EnemyStatBlockObject restored && restored.Id == enemy.Id
        && restored.State.Properties.SequenceEqual(enemy.State.Properties), "Stat blocks round-trip in board order.");
}

static void CheckMarkdownNotes()
{
    const string source = """
        # Session prep

        **Bold**, *italic*, `code`, and [a link](https://example.com).
        Second line.

        3. First item
        4. Second item

        > Quoted text

        ---

        ```text
        **literal**
        ```

        ![Portrait](https://example.com/image.png)
        """;
    var paragraphs = NoteMarkdown.Parse(source);
    Require(paragraphs[0].Heading == 1 && paragraphs[0].Text == "Session prep", "Headings display without Markdown delimiters.");
    var body = paragraphs[1];
    Require(body.Text == "Bold, italic, code, and a link.\nSecond line.", "Inline formatting preserves text and note line breaks.");
    Require(body.Spans.Select(span => (body.Text.Substring(span.Start, span.Length), span.Style))
        .SequenceEqual(new[]
        {
            ("Bold", NoteTextStyle.Bold), ("italic", NoteTextStyle.Italic),
            ("code", NoteTextStyle.Code), ("a link", NoteTextStyle.Link)
        }), "Inline spans carry formatting at the correct positions.");
    Require(paragraphs[2].Text == "3. First item" && paragraphs[3].Text == "4. Second item",
        "Ordered lists honor their starting number.");
    Require(paragraphs[4].Quote && paragraphs[5].Rule && paragraphs[6].Code && paragraphs[6].Text == "**literal**",
        "Quotes, rules, and fenced code are represented in the preview.");
    Require(paragraphs[7].Text == "Portrait" && NoteMarkdown.Parse("<b>plain</b>")[0].Text == "<b>plain</b>",
        "Images display alt text, and raw HTML remains text.");

    var editor = new BoardEditor();
    var note = new TextNoteObject { Text = "Plain text" };
    editor.AddObject(note, new Point(0, 0));
    editor.EditNote(note, source);
    Require(editor.Undo() && note.Text == "Plain text" && editor.Redo() && note.Text == source,
        "Board undo and redo preserve the Markdown source.");
    editor.ReplaceDocument(editor.CaptureDocument());
    Require(editor.Objects[0] is TextNoteObject restored && restored.Text == source,
        "Board snapshots keep the original Markdown as note text.");
}

static async System.Threading.Tasks.Task CheckGroupTransforms()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(900, 700);
    var interaction = new BoardInteraction(editor);
    Point Screen(Point world) => editor.Camera.WorldToScreen(world);
    var rectangle = new RectangleObject();
    var tray = new DiceTrayObject();
    var outside = new TextNoteObject();
    editor.AddObject(rectangle, new Point(-220, -100));
    editor.AddObject(tray, new Point(80, -30));
    editor.AddObject(outside, new Point(20, 200));
    var saved = editor.DocumentState;

    interaction.Press(Screen(new Point(-330, -185)), middleButton: false, clickCount: 1);
    interaction.Move(Screen(new Point(260, 62)));
    Require(interaction.Marquee.HasValue && interaction.Mode == InteractionMode.Marquee, "Blank-space drag previews a selection box.");
    interaction.Release(Screen(new Point(260, 62)));
    Require(editor.SelectedObjects.SequenceEqual(new BoardObject[] { rectangle, tray })
        && editor.DocumentState == saved, "A marquee selects intersecting blocks without changing the saved state.");

    Point trayCenter = Screen(tray.Bounds.Center);
    interaction.Press(trayCenter, middleButton: false, clickCount: 1, extendSelection: true);
    Require(editor.Selection == rectangle, "Shift-click toggles a selected object off.");
    interaction.Press(trayCenter, middleButton: false, clickCount: 1, extendSelection: true);
    Require(editor.SelectedObjects.Count == 2, "Shift-click adds the object back.");
    var originals = editor.SelectedObjects.Select(obj => obj.Bounds).ToArray();
    Vector translation = new(40, 25);
    Point dragStart = Screen(rectangle.Bounds.Center);
    interaction.Press(dragStart, middleButton: false, clickCount: 1);
    interaction.Move(dragStart + translation / 2);
    interaction.Release(dragStart + translation);
    Require(rectangle.Bounds.Position == originals[0].Position + translation
        && tray.Bounds.Position == originals[1].Position + translation
        && editor.Objects.SequenceEqual(new BoardObject[] { outside, rectangle, tray }),
        "Group dragging translates each widget and preserves their relative stacking.");

    Rect moved = BoardGeometry.GetSelectionBounds(editor.SelectedObjects);
    Point corner = Screen(moved.BottomRight);
    interaction.Press(corner, middleButton: false, clickCount: 1);
    interaction.Release(corner - new Vector(moved.Width / 2, moved.Height / 2));
    Rect scaled = BoardGeometry.GetSelectionBounds(editor.SelectedObjects);
    Require(scaled.TopLeft == moved.TopLeft && scaled.Width == moved.Width / 2 && scaled.Height == moved.Height / 2
        && tray.Size.Width == originals[1].Width / 2 && tray.LayoutScale == 0.5 && rectangle.LayoutScale == 0.5,
        "The opposite anchor, relative spacing, and widget contents scale uniformly.");

    Rect trayScreen = BoardGeometry.GetScreenBounds(editor.Camera, tray);
    Point roll = DiceTrayLayout.RollBounds(trayScreen, tray.LayoutScale, 4).Center;
    interaction.Press(roll, middleButton: false, clickCount: 1);
    Require(interaction.Mode == InteractionMode.WidgetPress, "A scaled button still receives clicks when grouped.");
    interaction.Release(roll)?.Invoke();
    Require(tray.LastRoll?.Values.Length == 4 && editor.SelectedObjects.Count == 2, "The button action preserves the group.");

    Require(editor.Undo() && tray.LayoutScale == 1 && BoardGeometry.GetSelectionBounds(editor.SelectedObjects) == moved,
        "One undo restores all geometry and content scales.");
    Require(editor.Undo() && rectangle.Bounds == originals[0] && tray.Bounds == originals[1]
        && editor.Objects.SequenceEqual(new BoardObject[] { rectangle, tray, outside }) && editor.DocumentState == saved,
        "One undo restores the entire move and original stacking order.");
    Require(editor.Redo() && editor.Redo() && BoardGeometry.GetSelectionBounds(editor.SelectedObjects) == scaled,
        "Redo restores both group gestures.");
    Require(editor.DeleteSelection() && editor.Objects.Count == 1 && editor.SelectedObjects.Count == 0
        && editor.Undo() && editor.SelectedObjects.Count == 2, "Group deletion and restoration are each atomic.");

    string path = Path.Combine(Path.GetTempPath(), $"gmstudio-group-{Guid.NewGuid():N}.gmboard");
    try
    {
        await editor.CaptureDocument().WriteAsync(path);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.Objects.OfType<DiceTrayObject>().Single().LayoutScale == 0.5 && editor.SelectedObjects.Count == 0,
            "The saved scale survives reopening and selection stays temporary.");

        var single = editor.Objects.OfType<DiceTrayObject>().Single();
        editor.SelectAt(single.Bounds.Center);
        Rect sizeBefore = single.Bounds;
        var topLeft = Screen(sizeBefore.TopLeft);
        interaction.Press(topLeft, middleButton: false, clickCount: 1, extendSelection: true);
        interaction.Release(topLeft - new Vector(sizeBefore.Width, sizeBefore.Height));
        Require(single.LayoutScale == 1 && single.Bounds.BottomRight == sizeBefore.BottomRight
            && single.Size.Width == sizeBefore.Width * 2, "Shift on a single corner applies universal scaling.");
    }
    finally
    {
        File.Delete(path);
    }
}

static void CheckWidgetClipboard()
{
    var editor = new BoardEditor();
    var note = new TextNoteObject { Text = "# Goblin camp", LayoutScale = 0.5 };
    var tray = new DiceTrayObject();
    editor.AddObject(note, new Point(-160, 10));
    editor.AddObject(tray, new Point(180, 90));
    tray.Roll(3);
    editor.ToggleSelection(note);
    var startState = editor.DocumentState;
    var payload = editor.CaptureSelection().ToClipboardData();
    Require(editor.DocumentState == startState, "Copying should not change history.");

    editor.DuplicateSelection();
    var duplicateNote = (TextNoteObject)editor.Objects[2];
    var duplicateTray = (DiceTrayObject)editor.Objects[3];
    Require(duplicateNote.Id != note.Id && duplicateTray.Id != tray.Id && duplicateNote.Text == note.Text
        && duplicateNote.LayoutScale == note.LayoutScale && duplicateTray.LastRoll == null,
        "Duplicates get fresh widget identities and persistent content only.");
    Require(duplicateNote.Position == note.Position + new Vector(24, 24)
        && duplicateTray.Position == tray.Position + new Vector(24, 24)
        && editor.SelectedObjects.SequenceEqual(new BoardObject[] { duplicateNote, duplicateTray }),
        "Duplicating preserves layout and stacking and selects the copies.");
    Require(editor.Undo() && editor.Objects.Count == 2 && editor.SelectedObjects.Contains(note)
        && editor.DocumentState == startState, "One undo removes the entire duplicated group.");
    Require(editor.Redo() && editor.Objects[2] == duplicateNote, "Redo restores the same copies.");

    var otherBoard = new BoardEditor();
    otherBoard.Camera.Position = new Point(250, -90);
    var snapshot = BoardDocument.FromClipboardData(payload);
    otherBoard.PasteWidgets(snapshot);
    var pastedNote = (TextNoteObject)otherBoard.Objects[0];
    var pastedTray = (DiceTrayObject)otherBoard.Objects[1];
    Require(pastedNote.Id != note.Id && pastedTray.Id != tray.Id && pastedNote.Id != duplicateNote.Id
        && pastedNote.Text == note.Text && pastedNote.LayoutScale == note.LayoutScale,
        "Clipboard data round-trips widget types, Markdown and scales with new identities.");
    Require(pastedTray.Position - pastedNote.Position == tray.Position - note.Position
        && BoardGeometry.GetSelectionBounds(otherBoard.SelectedObjects).Center == otherBoard.Camera.Position,
        "Paste centers the group in the destination view without changing its layout.");

    otherBoard.PasteWidgets(snapshot);
    Require(otherBoard.Objects[2].Position == pastedNote.Position + new Vector(24, 24)
        && otherBoard.Objects[3].Id != pastedTray.Id && otherBoard.Undo() && otherBoard.Objects.Count == 2,
        "Repeated paste offsets a fresh group and remains a single undo step.");
    otherBoard.EditNote(pastedNote, "Independent");
    Require(note.Text == "# Goblin camp", "Editing a copy does not change the original.");
}

static async System.Threading.Tasks.Task CheckStages()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var interaction = new BoardInteraction(editor);
    Point Screen(Point world) => editor.Camera.WorldToScreen(world);
    var inside = new RectangleObject { Size = new Size(40, 30) };
    var partial = new RectangleObject { Size = new Size(100, 50) };
    var headerCover = new RectangleObject { Size = new Size(60, 20) };
    editor.AddObject(inside, new Point(20, 20));
    editor.AddObject(partial, new Point(255, 40));
    editor.AddObject(headerCover, new Point(-160, -155));
    var stage = new StageObject { Style = new StageStyle("Goblin cave", 0xFF6778AB, 3) };
    editor.AddObject(stage, new Point(0, 0));
    var originalStage = stage.Bounds;
    var originalInside = inside.Bounds;
    var originalPartial = partial.Bounds;

    Require(BoardRenderer.ObjectPaintOrder(editor.Objects)
        .SequenceEqual(new BoardObject[] { stage, inside, partial, headerCover }),
        "A newly created Stage paints below existing widgets in their original order.");
    Require(editor.HitTest(headerCover.Bounds.Center) == headerCover, "Widgets hit before the stage regardless of list order.");
    Require(editor.HitTest(new Point(-230, 0)) == null && editor.HitTest(new Point(-270, 0)) == stage,
        "A stage interior acts like canvas while its border remains selectable.");
    interaction.Press(Screen(new Point(-235, -60)), false, 1);
    interaction.Release(Screen(new Point(80, 90)));
    Require(editor.Selection == inside, "A marquee can start inside a stage without selecting the backdrop.");

    Point header = new(-70, -155);
    var delta = new Vector(50, 25);
    interaction.Press(Screen(header), false, 1);
    interaction.Move(Screen(header) + delta / 2);
    interaction.Release(Screen(header) + delta);
    Require(stage.Position == originalStage.Position + delta && inside.Position == originalInside.Position + delta
        && partial.Bounds == originalPartial, "A header drag moves the stage and only its fully enclosed objects.");
    Require(editor.Selection == stage && BoardRenderer.ObjectPaintOrder(editor.Objects).First() == stage,
        "Selecting and dragging a Stage leaves it in the background layer.");
    Require(editor.Undo() && stage.Bounds == originalStage && inside.Bounds == originalInside,
        "One undo restores the stage and its contents together.");
    Require(editor.Redo() && stage.Position == originalStage.Position + delta, "Redo restores the entire stage drag.");
    Require(editor.Undo(), "Restore the original stage before testing Alt.");

    interaction.Press(Screen(header), false, 1, moveStageOnly: true);
    interaction.Release(Screen(header) + delta);
    Require(stage.Position == originalStage.Position + delta && inside.Bounds == originalInside,
        "Alt-drag moves only the stage.");
    Require(editor.Undo(), "Undo the Alt-drag.");
    var corner = Screen(stage.Bounds.BottomRight);
    interaction.Press(corner, false, 1);
    interaction.Release(corner + new Vector(40, 30));
    Require(stage.Size == new Size(originalStage.Width + 40, originalStage.Height + 30)
        && inside.Bounds == originalInside && partial.Bounds == originalPartial, "Resizing a stage only changes its boundary.");

    var navigation = new StageNavigation(editor);
    editor.Camera.RestoreView(new Point(-50, 90), 0.8);
    var previous = navigation.PersistentView;
    var selected = editor.Selection;
    var marker = editor.DocumentState.Edit;
    Require(!navigation.Press(9, false) && navigation.PersistentView == previous, "An unassigned number has no effect.");
    Require(navigation.Press(3, true) && navigation.IsTransitioning && editor.Camera.Position == previous.Position,
        "Peek starts a transition from the current view.");
    navigation.Advance(StageNavigation.TransitionDuration / 2);
    Require(editor.Camera.Position != previous.Position && editor.Camera.Position != stage.Bounds.Center,
        "The camera moves continuously toward the Stage.");
    Require(navigation.Press(3, true) && navigation.PersistentView == previous,
        "A repeating press must not replace the original camera view.");
    navigation.Advance(StageNavigation.TransitionDuration / 2);
    Require(editor.Camera.Position == stage.Bounds.Center
        && editor.Camera.Zoom == Math.Min(752 / stage.Size.Width, 552 / stage.Size.Height), "Peek fits the stage with padding.");
    Require(navigation.EndPeek() && navigation.PersistentView == previous && editor.Camera.Zoom == previous.Zoom,
        "Releasing Shift restores the exact original camera.");
    Require(navigation.Press(3, false) && editor.Camera.Position == previous.Position,
        "A still-held number must not become a permanent jump after releasing Shift.");
    navigation.Release(3);
    Require(navigation.Press(3, true) && navigation.Release(3) && navigation.PersistentView == previous,
        "Releasing the number also restores the original camera.");
    Require(navigation.Press(3, false) && editor.Selection == selected && editor.DocumentState.Edit == marker,
        "Permanent navigation preserves selection and adds no undo entry.");
    navigation.Advance(StageNavigation.TransitionDuration);
    Require(editor.Camera.Position == stage.Bounds.Center, "Permanent navigation centers the stage.");
    navigation.Release(3);
    editor.Camera.RestoreView(previous.Position, previous.Zoom);
    Require(navigation.Press(3, true) && navigation.Reset() && navigation.PersistentView == previous,
        "Losing activation resets held keys and restores the exact pre-Peek camera.");
    var fitCamera = new Camera2D { ViewportSize = new Size(800, 600) };
    Require(fitCamera.GetFitView(new Rect(0, 0, 12_000, 10_000), 24).Zoom == Camera2D.MinimumZoom,
        "Fitting a very large region clamps to the supported minimum.");
    Require(fitCamera.GetFitView(new Rect(0, 0, 12, 12), 24).Zoom == Camera2D.MaximumZoom,
        "Fitting a very small region clamps to the supported maximum.");

    var second = new StageObject();
    editor.AddObject(second, new Point(900, 0));
    Require(BoardRenderer.ObjectPaintOrder(editor.Objects).Take(2).SequenceEqual(new BoardObject[] { stage, second }),
        "Overlapping layers preserve the relative order of Stages.");
    editor.EditStage(second, new StageStyle("Road", 0xFFFFFFFF, 3));
    Require(second.Style.Hotkey == null && !editor.IsStageHotkeyAvailable(3, second),
        "Assignments are unique across all stages.");
    Rect allBounds = editor.Objects.Select(obj => obj.Bounds).Aggregate((left, right) => left.Union(right));
    var expectedFit = editor.Camera.GetFitView(allBounds, 24);
    Require(!navigation.Press(0, true) && navigation.Press(0, false) && navigation.PersistentView == expectedFit,
        "0 fits all Stages and widgets, including those without a Stage.");
    navigation.Advance(StageNavigation.TransitionDuration);
    Require((editor.Camera.Position, editor.Camera.Zoom) == expectedFit && editor.Selection == second,
        "Board fit ends at its exact target and leaves selection unchanged.");
    navigation.Release(0);
    Require(navigation.JumpTo(second), "An unassigned Stage is navigable from the sidebar.");
    navigation.Advance(StageNavigation.TransitionDuration / 2);
    navigation.InterruptTransition();
    var interrupted = navigation.PersistentView;
    navigation.Advance(StageNavigation.TransitionDuration);
    Require(navigation.PersistentView == interrupted && !navigation.IsTransitioning,
        "Manual input can interrupt a jump without snapping to its destination.");
    Require(!new StageNavigation(new BoardEditor()).FitBoard(), "Fit leaves an empty board alone.");
    editor.SelectAt(new Point(-70, -155));
    editor.DuplicateSelection();
    Require(editor.Selection is StageObject duplicate && duplicate.Style.Title == stage.Style.Title
        && duplicate.Style.Hotkey == null, "Duplicating a stage keeps its style and clears a conflicting number.");

    string path = Path.Combine(Path.GetTempPath(), $"gmstudio-stages-{Guid.NewGuid():N}.gmboard");
    try
    {
        await editor.CaptureDocument().WriteAsync(path);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.FindStage(3) is { } restored && restored.Id == stage.Id && restored.Style == stage.Style,
            "Stage IDs, titles, colors, and navigation numbers survive reopening.");
    }
    finally
    {
        File.Delete(path);
    }
}

static async System.Threading.Tasks.Task CheckLegacyBoards()
{
    const string legacy = """
        {"version":1,"camera":{"x":14,"y":-6,"zoom":1.1},"objects":[
          {"id":"ab8eb299-1d9a-471d-8a87-af99cbc905b9","type":"rectangle","x":10,"y":20,"width":200,"height":150},
          {"id":"e50f904a-85ac-4a14-88e2-512600a8737b","type":"textNote","x":50,"y":60,"width":240,"height":160,"text":"# Legacy note"}
        ]}
        """;
    const string scaledLegacy = """
        {"version":2,"camera":{"x":-4,"y":8,"zoom":0.8},"objects":[
          {"id":"2d63ecf2-4c3a-42dc-b654-58a9ba93f458","type":"diceTray","x":0,"y":10,"width":170,"height":73,"layoutScale":0.5}
        ]}
        """;
    string path = Path.Combine(Path.GetTempPath(), $"gmstudio-legacy-{Guid.NewGuid():N}.gmboard");
    try
    {
        var editor = new BoardEditor();
        await File.WriteAllTextAsync(path, legacy);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.Objects[0] is RectangleObject && editor.Objects[1] is TextNoteObject { Text: "# Legacy note" }
            && editor.Objects.All(obj => obj.LayoutScale == 1) && editor.Camera.Position == new Point(14, -6)
            && editor.Camera.Zoom == 1.1, "Version 1 boards load without Stage or scale fields.");
        await File.WriteAllTextAsync(path, scaledLegacy);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.Objects[0] is DiceTrayObject { LayoutScale: 0.5 }
            && editor.Objects[0].Size == new Size(170, 73) && editor.Camera.Zoom == 0.8,
            "Version 2 boards keep their widget scales without Stage fields.");
    }
    finally
    {
        File.Delete(path);
    }
}

static void CheckImageCropGeometry()
{
    var pixels = new PixelSize(300, 150);
    var shown = new Rect(40, 100, 600, 300);
    var crop = ImageCrop.FromDrag(new Point(640, 380), new Point(340, 140), shown, pixels);
    Require(crop == new ImageCrop(150, 20, 150, 120), "A reverse drag maps the preview to source pixels.");
    Require(crop.MapTo(shown, pixels) == new Rect(340, 140, 300, 240),
        "The crop overlay maps back to the same part of the preview.");
    Require(ImageCrop.FromDrag(new Point(40, 100), new Point(800, 500), shown, pixels) == ImageCrop.Full(pixels),
        "Dragging outside the preview clamps the crop to the image.");
    Require(crop.Fits(pixels) && !new ImageCrop(260, 20, 50, 50).Fits(pixels)
        && !new ImageCrop(0, 0, 0, 2).Fits(pixels), "Invalid crop dimensions are rejected.");
}

static async System.Threading.Tasks.Task CheckCounters()
{
    var config = CounterState.Default with { Minimum = -3, Maximum = 4, Current = 3, Step = 2, ResetValue = -1 };
    Require(config.Change(true).Current == 4 && config.WithValue(-2).Change(false).Current == -3
        && config.Reset().Current == -1 && config.SegmentCount == 4, "Counters enforce configured limits and reset.");
    Require((config with { EnforceMaximum = false }).Change(true).Current == 5
        && (config with { EnforceMinimum = false }).WithValue(-8).Current == -8, "Each bound can be disabled independently.");
    var large = config with { Minimum = long.MinValue, Maximum = long.MaxValue, Current = 0, Step = 1 };
    Require(large.Progress == 0.5 && large.SegmentCount == CounterState.MaximumSegments
        && large.WithValue(long.MaxValue).Change(true).Current == long.MaxValue
        && large.WithValue(long.MinValue).Change(false).Current == long.MinValue, "Extreme ranges never overflow.");
    Require((config with { Minimum = 4, Maximum = 4, Current = 4, ResetValue = 4 }).Progress == 1
        && !(config with { Step = 0 }).IsValid(), "Equal endpoints and invalid steps are handled safely.");

    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var interaction = new BoardInteraction(editor);
    var counter = new CounterObject { State = config };
    editor.AddObject(counter, new Point(0, 0));
    var bounds = BoardGeometry.GetScreenBounds(editor.Camera, counter);
    Point plus = CounterLayout.ActionBounds(bounds, 1, CounterAction.Plus, config.Mode).Center;
    interaction.Press(plus, false, 1);
    Require(interaction.Mode == InteractionMode.WidgetPress && counter.State.Current == 3,
        "Counter buttons wait for release and do not drag.");
    interaction.Release(plus)?.Invoke();
    Require(counter.State.Current == 4 && editor.Undo() && counter.State == config
        && editor.Redo() && counter.State.Current == 4, "A button adjustment is exactly one undo step.");
    var clock = counter.State with { Mode = CounterDisplayMode.ProgressClock, Segments = 8 };
    editor.UpdateCounter(counter, clock);
    Require(counter.State.Current == 4 && editor.Undo() && counter.State.Mode == CounterDisplayMode.Numerical
        && editor.Redo() && counter.State == clock, "Display modes preserve values and are undoable.");
    editor.DuplicateSelection();
    Require(editor.Selection is CounterObject copy && copy.Id != counter.Id && copy.State == clock,
        "Duplication preserves settings and creates an independent counter.");
    var clipboard = BoardDocument.FromClipboardData(editor.CaptureSelection().ToClipboardData());
    editor.PasteWidgets(clipboard);
    Require(editor.Selection is CounterObject pasted && pasted.Id != counter.Id && pasted.State == clock,
        "Clipboard paste retains the counter configuration.");
    string path = Path.Combine(Path.GetTempPath(), $"gmstudio-counter-{Guid.NewGuid():N}.gmboard");
    try
    {
        await editor.CaptureDocument().WriteAsync(path);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.Objects.OfType<CounterObject>().Count(item => item.State == clock) == 3,
            "Counter settings survive a board file round-trip.");
    }
    finally { File.Delete(path); }
}

static async System.Threading.Tasks.Task CheckAudio()
{
    string source = Path.GetFullPath("track.wav");
    var settings = new AudioSettings("Waterfall", new AudioAsset(source, 10), 0.8, true, true, 2);
    var editor = new BoardEditor();
    var audio = new AudioObject(settings);
    editor.AddObject(audio, new Point(0, 0));
    editor.DuplicateSelection();
    var duplicate = (AudioObject)editor.Selection!;
    Require(duplicate.Id != audio.Id && duplicate.Settings == settings, "Audio duplication preserves settings and gives a new ID.");
    var voices = new System.Collections.Generic.List<FakeAudioVoice>();
    using var mixer = new AudioMixer(_ =>
    {
        var voice = new FakeAudioVoice();
        voices.Add(voice);
        return voice;
    });
    void Sync() => mixer.Sync(editor.Objects.OfType<AudioObject>().ToDictionary(track => track.Id, track => track.Settings));
    AudioStatus State(AudioObject track) => mixer.Snapshot()[track.Id];
    Sync();
    Require(voices.Count == 0 && !State(audio).IsActive && !State(duplicate).IsActive, "Import and duplication do not open playback.");
    var saved = editor.DocumentState;
    mixer.Execute(audio.Id, AudioCommand.Play);
    mixer.Tick(1);
    var first = voices[0];
    Require(State(audio).Phase == AudioPhase.FadingIn && !State(duplicate).IsActive && first.LastGain == 0.4,
        "Playback and fade-in belong to the selected player only.");
    mixer.Execute(audio.Id, AudioCommand.Pause);
    mixer.Tick(0.5);
    Require(State(audio).Phase == AudioPhase.FadingOut && first.LastGain == 0.2, "Pause begins a fade without pausing early.");
    mixer.Execute(audio.Id, AudioCommand.Play);
    Require(first.LastGain == 0.2, "Play reverses the fade from its current gain.");
    mixer.Tick(0.5);
    mixer.Master = 0.5;
    mixer.PreviewVolume(audio.Id, 0.4);
    Require(first.LastGain == 0.1, "Gain combines target volume, fade envelope, and master gain.");
    mixer.Muted = true;
    mixer.Tick(0);
    Require(first.LastGain == 0 && State(audio).IsActive && editor.DocumentState == saved, "Mute is transient and keeps playback active.");
    mixer.Muted = false;
    mixer.PreviewVolume(audio.Id, null);
    mixer.Tick(1);
    Require(first.LastGain == 0.4, "Unmute restores the audible mix.");
    mixer.Execute(audio.Id, AudioCommand.Pause);
    mixer.Tick(2);
    Require(State(audio).Phase == AudioPhase.Paused && State(audio).IsActive, "Paused tracks remain active.");
    mixer.Execute(audio.Id, AudioCommand.Seek, 0.6);
    Require(first.Position == 6 && State(audio).Phase == AudioPhase.Paused, "Seeking a paused track does not start it.");
    mixer.Execute(audio.Id, AudioCommand.Restart);
    mixer.Execute(duplicate.Id, AudioCommand.Play);
    Require(first.Position == 0 && voices.Count == 2 && State(duplicate).IsActive, "Restart resets only its own player.");
    editor.UpdateAudio(audio, settings with { Loop = false });
    Sync();
    first.Position = 9.5;
    mixer.Tick(1);
    Require(!first.Looping && State(audio).Phase == AudioPhase.FadingOut, "Disabling loop allows the final fade.");
    first.Ended = true;
    mixer.Tick(0.5);
    Require(State(audio).Phase == AudioPhase.Finished && first.Disposed, "Natural completion releases resources.");
    mixer.StopAll();
    mixer.Tick(2);
    Require(!State(duplicate).IsActive && voices[1].Disposed, "Stop all respects individual fades and releases stopped players.");
    mixer.Execute(duplicate.Id, AudioCommand.Play);
    editor.DeleteSelection();
    Sync();
    Require(voices[2].Disposed && !mixer.Snapshot().ContainsKey(duplicate.Id), "Removing a widget releases its audio immediately.");
    Require(editor.Undo(), "Undo can restore an audio widget.");
    Sync();
    Require(!State(duplicate).IsActive, "Undo deletion does not restart audio.");
    mixer.Execute(duplicate.Id, AudioCommand.Play);
    editor.UpdateAudio(duplicate, settings with { Asset = new AudioAsset(Path.GetFullPath("replacement.flac")) });
    Sync();
    Require(voices[3].Disposed && !State(duplicate).IsActive, "Replacing a source disposes its old voice.");

    string path = Path.Combine(Path.GetTempPath(), $"gmstudio-audio-{Guid.NewGuid():N}.gmboard");
    try
    {
        await editor.CaptureDocument().WriteAsync(path);
        editor.ReplaceDocument(await BoardDocument.ReadAsync(path));
        Require(editor.Objects.OfType<AudioObject>().Any(track => track.Settings == settings with { Loop = false }),
            "Audio configuration and unavailable local references survive document loading.");
        editor.ReplaceDocument(BoardDocument.Empty);
        Sync();
        Require(mixer.Snapshot().Count == 0, "Replacing the board removes all players.");
    }
    finally { File.Delete(path); }
}

static void CheckPeekWidgetControls()
{
    var editor = new BoardEditor();
    editor.Camera.ViewportSize = new Size(800, 600);
    var counter = new CounterObject();
    var selected = new RectangleObject();
    editor.AddObject(counter, new Point(0, 0));
    editor.AddObject(selected, new Point(300, 180));
    var interaction = new BoardInteraction(editor);
    Rect bounds = BoardGeometry.GetScreenBounds(editor.Camera, counter);
    Point plus = CounterLayout.ActionBounds(bounds, 1, CounterAction.Plus, counter.State.Mode).Center;
    Require(!interaction.PressWidgetDuringPeek(new Point(bounds.Center.X, bounds.Y + 15)),
        "A widget body does not start a drag during Peek.");
    Require(interaction.PressWidgetDuringPeek(plus), "A widget button can be pressed during Peek.");
    interaction.Release(plus)?.Invoke();
    Require(counter.State.Current == 1 && editor.Selection == selected && editor.Objects[0] == counter,
        "Peek activates the control without changing selection or stacking.");
    Require(interaction.PressWidgetDuringPeek(plus), "The control can be pressed again.");
    interaction.EndGesture();
    interaction.Release(plus)?.Invoke();
    Require(counter.State.Current == 1, "Ending Peek mid-press cancels the gesture.");
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

file sealed class FakeAudioVoice : IAudioVoice
{
    public double Position { get; set; }
    public double Duration => 10;
    public bool Ended { get; set; }
    public bool Looping { get; private set; }
    public bool Loop { set => Looping = value; }
    public double LastGain { get; private set; }
    public double Gain { set => LastGain = value; }
    public bool Disposed { get; private set; }
    public void Play() => Ended = false;
    public void Pause() { }
    public void Seek(double seconds) => Position = seconds;
    public void Dispose() => Disposed = true;
}
