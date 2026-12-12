using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GMStudio.Core;
using GMStudio.Models;
using GMStudio.Models.Board;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GMStudio.Controls;

public class BoardViewport : Control
{
    private readonly BoardEditor _editor = new(includeDemoObjects: true);
    private Camera2D Camera => _editor.Camera;

    private readonly BoardRenderer _renderer;

    private BoardObject? SelectedObject => _editor.Selection;
    private readonly BoardInteraction _interaction;
    private readonly AudioService _audio = new();
    private readonly DispatcherTimer _audioTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private IReadOnlyDictionary<Guid, AudioStatus>? _lastAudioSnapshot;
    private readonly StageNavigation _stageNavigation;
    private readonly DispatcherTimer _cameraTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _cameraClock = new();
    private IPointer? _activePointer;
    private readonly SemaphoreSlim _clipboardCommands = new(1);
    private int _documentGeneration;

    private static readonly DataFormat<byte[]> WidgetClipboardFormat =
        DataFormat.CreateBytesApplicationFormat("GMStudio.Widgets");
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
    internal event Action<StageObject>? EditStageRequested;
    internal event Action<ImageObject>? CropImageRequested;
    internal event Action<CounterObject, bool>? EditCounterRequested;
    internal event Action<AudioObject>? EditAudioRequested;
    internal event Action? AudioUpdated;
    internal event Action<string>? ClipboardFailed;
    internal bool IsInteracting => _interaction.Mode != InteractionMode.Idle;
    internal IEnumerable<StageObject> Stages => _editor.Objects.OfType<StageObject>();
    internal IEnumerable<AudioObject> AudioWidgets => _editor.Objects.OfType<AudioObject>();
    internal (object? Edit, Point Position, double Zoom) DocumentState
    {
        get
        {
            var (position, zoom) = _stageNavigation.PersistentView;
            return (_editor.DocumentState.Edit, position, zoom);
        }
    }

    internal BoardDocument CaptureDocument()
    {
        var (position, zoom) = _stageNavigation.PersistentView;
        return _editor.CaptureDocument() with { Camera = new BoardCamera(position.X, position.Y, zoom) };
    }

    internal void ReplaceDocument(BoardDocument document)
    {
        ResetStageNavigation();
        InterruptCameraTransition();
        _editor.ReplaceDocument(document);
        SyncAudio(replace: true);
        _documentGeneration++;
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    private bool _hasSelection;
    public bool HasSelection => _hasSelection;

    public BoardViewport()
    {
        _renderer = new BoardRenderer(Camera, _audio);
        _interaction = new BoardInteraction(_editor, _audio);
        _audioTimer.Tick += (_, _) =>
        {
            var snapshot = _audio.Snapshot;
            if (ReferenceEquals(snapshot, _lastAudioSnapshot))
                return;
            _lastAudioSnapshot = snapshot;
            InvalidateVisual();
            AudioUpdated?.Invoke();
        };
        _stageNavigation = new StageNavigation(_editor);
        _cameraTimer.Tick += (_, _) =>
        {
            _stageNavigation.Advance(_cameraClock.Elapsed);
            _cameraClock.Restart();
            UpdateCameraTimer();
            InvalidateVisual();
        };
        _interaction.EditNoteRequested += note => EditNoteRequested?.Invoke(note);
        _interaction.EditInitiativeRequested += tracker => EditInitiativeRequested?.Invoke(tracker);
        _interaction.EditEnemyRequested += enemy => EditEnemyRequested?.Invoke(enemy);
        _interaction.EditStageRequested += stage => EditStageRequested?.Invoke(stage);
        _interaction.CropImageRequested += image => CropImageRequested?.Invoke(image);
        _interaction.EditCounterRequested += (counter, valueOnly) => EditCounterRequested?.Invoke(counter, valueOnly);
        _interaction.EditAudioRequested += track => EditAudioRequested?.Invoke(track);
        ClipToBounds = true;
        Focusable = true;
        _editor.SelectionChanged += (_, _) =>
            SetAndRaise(HasSelectionProperty, ref _hasSelection, _editor.SelectedObjects.Count > 0);
        _editor.DocumentChanged += (_, _) =>
        {
            SyncAudio();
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

        if (_stageNavigation.IsPeeking)
        {
            if (kind == PointerUpdateKind.LeftButtonPressed && _interaction.PressWidgetDuringPeek(point.Position))
            {
                _activePointer = e.Pointer;
                e.Pointer.Capture(this);
                UpdateCameraTimer();
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }

        InterruptCameraTransition();
        BoardPressStarting?.Invoke();
        bool middleButton = kind == PointerUpdateKind.MiddleButtonPressed;
        if (!middleButton)
            Focus();

        _interaction.Press(point.Position, middleButton, e.ClickCount, e.KeyModifiers.HasFlag(KeyModifiers.Shift),
            e.KeyModifiers.HasFlag(KeyModifiers.Alt));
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
            SetResizeCursor(_stageNavigation.IsPeeking ? ResizeHandle.None : _interaction.GetResizeCursor(current));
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

        SetResizeCursor(!_stageNavigation.IsPeeking && new Rect(Bounds.Size).Contains(point.Position)
            ? _interaction.GetResizeCursor(point.Position)
            : ResizeHandle.None);
        InvalidateVisual();
        UpdateCameraTimer();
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
        UpdateCameraTimer();
        SetResizeCursor(ResizeHandle.None);
        InvalidateVisual();
    }

    public void AddRectangle() => AddObject(new RectangleObject());

    internal void AddStage(StageStyle style) => AddObject(new StageObject { Style = style });

    internal void EditStage(StageObject stage, StageStyle style)
    {
        if (!IsInteracting)
            _editor.EditStage(stage, style);
    }

    internal bool IsStageHotkeyAvailable(int number, StageObject? stage) => _editor.IsStageHotkeyAvailable(number, stage);

    internal bool NavigateToStage(int number, bool peek) => StartNavigation(() => _stageNavigation.Press(number, peek));

    internal bool JumpToStage(StageObject stage) => StartNavigation(() => _stageNavigation.JumpTo(stage));

    internal bool FitBoard() => StartNavigation(_stageNavigation.FitBoard);

    private bool StartNavigation(Func<bool> navigate)
    {
        if (IsInteracting)
            return false;

        Camera.ViewportSize = Bounds.Size;
        if (!navigate())
            return false;

        SetResizeCursor(ResizeHandle.None);
        UpdateCameraTimer();
        InvalidateVisual();
        return true;
    }

    internal bool ReleaseStageNumber(int number) => RefreshAfterPeek(_stageNavigation.Release(number));

    internal bool ReleaseStageShift() => RefreshAfterPeek(_stageNavigation.EndPeek());

    internal void ResetStageNavigation() => RefreshAfterPeek(_stageNavigation.Reset());

    private bool RefreshAfterPeek(bool restored)
    {
        if (restored)
        {
            if (_interaction.Mode == InteractionMode.WidgetPress && _activePointer is { } pointer)
            {
                _activePointer = null;
                _interaction.EndGesture();
                if (pointer.Captured == this)
                    pointer.Capture(null);
            }
            UpdateCameraTimer();
            InvalidateVisual();
        }
        return restored;
    }

    private void UpdateCameraTimer()
    {
        if (!_stageNavigation.IsTransitioning || (_stageNavigation.IsPeeking && IsInteracting))
        {
            _cameraTimer.Stop();
            _cameraClock.Reset();
        }
        else if (!_cameraTimer.IsEnabled)
        {
            _cameraClock.Restart();
            _cameraTimer.Start();
        }
    }

    private void InterruptCameraTransition()
    {
        _stageNavigation.InterruptTransition();
        UpdateCameraTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _audioTimer.Stop();
        _audio.Sync(Array.Empty<AudioObject>(), replace: true);
        ResetStageNavigation();
        InterruptCameraTransition();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SyncAudio();
    }

    private void SyncAudio(bool replace = false)
    {
        _audio.Sync(AudioWidgets, replace);
        if (AudioWidgets.Any() && this.IsAttachedToVisualTree())
            _audioTimer.Start();
        else
            _audioTimer.Stop();
        AudioUpdated?.Invoke();
    }

    internal void CloseAudio()
    {
        _audioTimer.Stop();
        _audio.Dispose();
    }

    internal AudioStatus GetAudioStatus(Guid id) => _audio.Get(id);
    internal void AudioTransport(AudioObject track, AudioCommand command, double fraction = 0) =>
        _audio.Send(track.Id, command, fraction);
    internal void PreviewAudioVolume(AudioObject track, double? volume) => _audio.Preview(track.Id, volume);
    internal void SetMasterAudio(double volume, bool mute) => _audio.SetMaster(volume, mute);
    internal void StopAllAudio() => _audio.StopAll();
    internal void AddAudio(AudioSettings settings) => AddObject(new AudioObject(settings));
    internal void UpdateAudio(AudioObject track, AudioSettings settings) => _editor.UpdateAudio(track, settings);
    internal bool LocateAudio(AudioObject track) => StartNavigation(() => _stageNavigation.Center(track.Bounds.Center));

    internal void AddDiceTray() => AddObject(new DiceTrayObject());

    internal void AddCounter(CounterState state) => AddObject(new CounterObject { State = state });

    internal void UpdateCounter(CounterObject counter, CounterState state)
    {
        if (!IsInteracting)
            _editor.UpdateCounter(counter, state);
    }

    internal void AddEnemy(EnemyStats state) => AddObject(new EnemyStatBlockObject { State = state });

    internal void EditEnemy(EnemyStatBlockObject enemy, EnemyStats state)
    {
        if (!IsInteracting)
            _editor.EditEnemy(enemy, state);
    }

    internal void AddImage(byte[] data) => AddObject(new ImageObject(data));

    internal void AddMini(byte[] data) => AddObject(new ImageObject(data, isMini: true));

    internal void CropImage(ImageObject image, ImageCrop crop)
    {
        if (!IsInteracting)
            _editor.CropImage(image, crop);
    }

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

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (IsInteracting || _stageNavigation.IsPeeking || e.Handled)
            return;

        if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.C or Key.V or Key.D)
        {
            if (e.Key != Key.V && !HasSelection)
                return;

            e.Handled = true;
            await RunClipboardCommandAsync(e.Key);
        }
        else if (e.Key == Key.L && e.KeyModifiers == KeyModifiers.None && SelectedObject is ImageObject image)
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
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None && SelectedObject is StageObject stage)
        {
            e.Handled = true;
            EditStageRequested?.Invoke(stage);
        }
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None
                 && SelectedObject is ImageObject { IsLocked: false } selectedImage)
        {
            e.Handled = true;
            CropImageRequested?.Invoke(selectedImage);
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

    private async Task RunClipboardCommandAsync(Key key)
    {
        int generation = _documentGeneration;
        var topLevel = TopLevel.GetTopLevel(this);
        await _clipboardCommands.WaitAsync();
        try
        {
            if (generation != _documentGeneration || IsInteracting)
                return;

            if (key == Key.D)
            {
                _editor.DuplicateSelection();
                SetResizeCursor(ResizeHandle.None);
            }
            else if (topLevel?.Clipboard is { } clipboard)
            {
                if (key == Key.C && HasSelection)
                {
                    var snapshot = _editor.CaptureSelection();
                    await clipboard.SetValueAsync(WidgetClipboardFormat, snapshot.ToClipboardData());
                    await clipboard.FlushAsync();
                }
                else if (key == Key.V)
                {
                    var data = await clipboard.TryGetValueAsync(WidgetClipboardFormat);
                    if (data != null && generation == _documentGeneration && !IsInteracting
                        && TopLevel.GetTopLevel(this) == topLevel)
                    {
                        _editor.PasteWidgets(BoardDocument.FromClipboardData(data));
                        SetResizeCursor(ResizeHandle.None);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
                                      or ExternalException or JsonException or NotSupportedException)
        {
            ClipboardFailed?.Invoke(ex.Message);
        }
        finally
        {
            _clipboardCommands.Release();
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
        if (_stageNavigation.IsPeeking)
        {
            e.Handled = true;
            return;
        }

        InterruptCameraTransition();
        Camera.ViewportSize = Bounds.Size;
        Point current = e.GetPosition(this);
        _interaction.Zoom(current, e.Delta.Y);
        if (!IsInteracting)
            SetResizeCursor(_interaction.GetResizeCursor(current));

        InvalidateVisual();
        e.Handled = true;
    }
}
