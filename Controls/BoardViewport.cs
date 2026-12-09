using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;
using System;

namespace GMStudio.Controls;

public class BoardViewport : Control
{
    private readonly BoardEditor _editor = new(includeDemoObjects: true);
    private Camera2D Camera => _editor.Camera;

    private readonly BoardRenderer _renderer;

    private BoardObject? SelectedObject => _editor.Selection;
    private readonly BoardInteraction _interaction;
    private IPointer? _activePointer;

    private static readonly Cursor HorizontalResizeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor VerticalResizeCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor NorthwestResizeCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor NortheastResizeCursor = new(StandardCursorType.TopRightCorner);

    public static readonly DirectProperty<BoardViewport, bool> HasSelectionProperty =
        AvaloniaProperty.RegisterDirect<BoardViewport, bool>(nameof(HasSelection), board => board.HasSelection);

    internal event EventHandler? DocumentChanged;
    internal event Action<TextNoteObject>? EditNoteRequested;
    internal event Action? BoardPressStarting;
    internal event Action<InitiativeTrackerObject>? EditInitiativeRequested;
    internal event Action<EnemyStatBlockObject>? EditEnemyRequested;
    internal bool IsInteracting => _interaction.Mode != InteractionMode.Idle;
    internal (object? Edit, Point Position, double Zoom) DocumentState => _editor.DocumentState;

    internal BoardDocument CaptureDocument() => _editor.CaptureDocument();

    internal void ReplaceDocument(BoardDocument document)
    {
        _editor.ReplaceDocument(document);
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    private bool _hasSelection;
    public bool HasSelection => _hasSelection;

    public BoardViewport()
    {
        _renderer = new BoardRenderer(Camera);
        _interaction = new BoardInteraction(_editor);
        _interaction.EditNoteRequested += note => EditNoteRequested?.Invoke(note);
        _interaction.EditInitiativeRequested += tracker => EditInitiativeRequested?.Invoke(tracker);
        _interaction.EditEnemyRequested += enemy => EditEnemyRequested?.Invoke(enemy);
        ClipToBounds = true;
        Focusable = true;
        _editor.SelectionChanged += (_, _) =>
            SetAndRaise(HasSelectionProperty, ref _hasSelection, _editor.SelectedObjects.Count > 0);
        _editor.DocumentChanged += (_, _) =>
        {
            InvalidateVisual();
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        Camera.ViewportSize = Bounds.Size;
        _renderer.Render(context, _editor.Objects, _editor.SelectedObjects, _interaction.Marquee);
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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsInteracting)
            return;

        Camera.ViewportSize = Bounds.Size;
        var point = e.GetCurrentPoint(this);
        var kind = point.Properties.PointerUpdateKind;
        if (kind is not (PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.MiddleButtonPressed))
            return;

        BoardPressStarting?.Invoke();
        bool middleButton = kind == PointerUpdateKind.MiddleButtonPressed;
        if (!middleButton)
            Focus();

        _interaction.Press(point.Position, middleButton, e.ClickCount, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        SetResizeCursor(_interaction.GetResizeCursor(point.Position));
        if (IsInteracting)
        {
            _activePointer = e.Pointer;
            e.Pointer.Capture(this);
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_activePointer != null && e.Pointer != _activePointer)
            return;

        Camera.ViewportSize = Bounds.Size;
        Point current = e.GetPosition(this);
        if (!IsInteracting)
        {
            SetResizeCursor(_interaction.GetResizeCursor(current));
            return;
        }

        _interaction.Move(current);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer != _activePointer)
            return;

        var point = e.GetCurrentPoint(this);
        var release = _interaction.Mode == InteractionMode.Panning
            ? PointerUpdateKind.MiddleButtonReleased
            : PointerUpdateKind.LeftButtonReleased;
        if (point.Properties.PointerUpdateKind != release)
            return;

        Camera.ViewportSize = Bounds.Size;
        var activate = _interaction.Release(point.Position);
        _activePointer = null;
        if (e.Pointer.Captured == this)
            e.Pointer.Capture(null);

        SetResizeCursor(new Rect(Bounds.Size).Contains(point.Position)
            ? _interaction.GetResizeCursor(point.Position)
            : ResizeHandle.None);
        InvalidateVisual();
        e.Handled = true;
        activate?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer != _activePointer)
            return;

        _activePointer = null;
        _interaction.EndGesture();
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    public void AddRectangle() => AddObject(new RectangleObject());

    internal void AddDiceTray() => AddObject(new DiceTrayObject());

    internal void AddEnemy(EnemyStats state) => AddObject(new EnemyStatBlockObject { State = state });

    internal void EditEnemy(EnemyStatBlockObject enemy, EnemyStats state)
    {
        if (!IsInteracting)
            _editor.EditEnemy(enemy, state);
    }

    internal void AddImage(byte[] data) => AddObject(new ImageObject(data));

    internal void AddInitiativeTracker(InitiativeState state) =>
        AddObject(new InitiativeTrackerObject { State = state });

    internal void EditInitiative(InitiativeTrackerObject tracker, InitiativeState state)
    {
        if (!IsInteracting)
            _editor.EditInitiative(tracker, state);
    }

    internal TextNoteObject CreateNoteDraft()
    {
        var note = new TextNoteObject();
        note.Position = Camera.Position - new Vector(note.Size.Width / 2, note.Size.Height / 2);
        return note;
    }

    internal void AddNote(TextNoteObject note) => _editor.AddObject(note, note.Bounds.Center);

    internal Rect GetNoteScreenBounds(TextNoteObject note)
    {
        Camera.ViewportSize = Bounds.Size;
        return BoardGeometry.GetScreenBounds(Camera, note);
    }

    internal void RevealNoteForEditing(TextNoteObject note)
    {
        if (GetNoteScreenBounds(note).Intersects(new Rect(Bounds.Size)))
            return;

        Camera.Position = note.Bounds.Center;
        _editor.NotifyCameraChanged();
    }

    internal void EditNote(TextNoteObject note, string text)
    {
        if (!IsInteracting)
            _editor.EditNote(note, text);
    }

    private void AddObject(BoardObject obj)
    {
        if (IsInteracting)
            return;

        Camera.ViewportSize = Bounds.Size;
        _editor.AddObject(obj, Camera.ScreenToWorld(new Rect(Bounds.Size).Center));
        SetResizeCursor(ResizeHandle.None);
        Focus();
    }

    public bool DeleteSelection()
    {
        if (IsInteracting || !_editor.DeleteSelection())
            return false;

        SetResizeCursor(ResizeHandle.None);
        Focus();
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (IsInteracting || e.Handled)
            return;

        if (e.Key == Key.L && e.KeyModifiers == KeyModifiers.None && SelectedObject is ImageObject image)
        {
            _editor.ToggleImageLock(image);
            SetResizeCursor(ResizeHandle.None);
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None && SelectedObject is TextNoteObject note)
        {
            e.Handled = true;
            EditNoteRequested?.Invoke(note);
        }
        else if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None)
            e.Handled = DeleteSelection();
        else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = _editor.Undo();
            if (e.Handled)
                SetResizeCursor(ResizeHandle.None);
        }
        else if ((e.Key == Key.Y && e.KeyModifiers == KeyModifiers.Control)
                 || (e.Key == Key.Z && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)))
        {
            e.Handled = _editor.Redo();
            if (e.Handled)
                SetResizeCursor(ResizeHandle.None);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!IsInteracting)
            SetResizeCursor(ResizeHandle.None);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        Camera.ViewportSize = Bounds.Size;
        Point current = e.GetPosition(this);
        _interaction.Zoom(current, e.Delta.Y);
        if (!IsInteracting)
            SetResizeCursor(_interaction.GetResizeCursor(current));

        InvalidateVisual();
        e.Handled = true;
    }
}
