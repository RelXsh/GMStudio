using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using GMStudio.Models;

namespace GMStudio.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType BoardFileType = new("GMStudio board")
    {
        Patterns = ["*.gmboard"]
    };

    private string? _boardPath;
    private (object? Edit, Point Position, double Zoom) _savedState;
    private bool _fileActionRunning;
    private bool _closeConfirmed;
    private InlineNoteEdit? _noteEdit;

    private sealed record InlineNoteEdit(TextNoteObject Note, TextBox Input, bool IsNew);

    private bool IsDirty => Board.DocumentState != _savedState;

    public MainWindow()
    {
        InitializeComponent();
        _savedState = Board.DocumentState;
        Board.DocumentChanged += (_, _) =>
        {
            UpdateTitle();
            PositionNoteEditor();
            if (StagePanel.IsVisible)
                RefreshStageList();
        };
        Board.SizeChanged += (_, _) => PositionNoteEditor();
        Board.BoardPressStarting += () => FinishNoteEdit(apply: true);
        Board.EditNoteRequested += OnEditNote;
        Board.EditInitiativeRequested += OnEditInitiative;
        Board.EditEnemyRequested += OnEditEnemy;
        Board.EditStageRequested += async stage => await EditStageAsync(stage);
        InitializeAudioMixer();
        Board.EditCounterRequested += async (counter, valueOnly) =>
        {
            var dialog = new CounterEditor(counter.State, valueOnly);
            if (await dialog.ShowDialog<CounterState?>(this) is { } state)
                Board.UpdateCounter(counter, state);
            Board.Focus();
        };
        Board.CropImageRequested += async image =>
        {
            var cropEditor = new ImageCropEditor(image);
            if (await cropEditor.ShowDialog<bool>(this))
                Board.CropImage(image, cropEditor.Crop);
            Board.Focus();
        };
        AddHandler(InputElement.KeyUpEvent, OnStageKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => Board.ResetStageNavigation();
        Board.ClipboardFailed += async message =>
            await ShowDialogAsync("Clipboard error", message, ("OK", FileChoice.Cancel));
        PopulateWidgetGallery();
        WidgetSearch.TextChanged += (_, _) => FilterWidgets();
        WidgetGallery.AddHandler(InputElement.KeyDownEvent, OnGalleryKeyDown, RoutingStrategies.Tunnel);
        UpdateTitle();
    }

    private void OnToggleGallery(object? sender, RoutedEventArgs e)
    {
        if (WidgetGallery.IsVisible)
            CloseGallery();
        else
            OpenGallery();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !Editor.IsEnabled || Board.IsInteracting || e.Source is TextBox
            || WidgetSearch.IsFocused || _noteEdit?.Input.IsFocused == true)
            return;

        if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Shift)
        {
            OpenGallery();
            e.Handled = true;
        }
        else if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && StageNumber(e.Key) is int number)
            e.Handled = Board.NavigateToStage(number, peek: e.KeyModifiers == KeyModifiers.Shift);
    }

    private void OpenGallery()
    {
        StagePanel.IsVisible = false;
        AudioPanel.IsVisible = false;
        WidgetGallery.IsVisible = true;
        WidgetSearch.Focus();
        WidgetSearch.SelectAll();
    }

    private void CloseGallery()
    {
        WidgetGallery.IsVisible = false;
        Board.Focus();
    }

    private void FilterWidgets()
    {
        var terms = (WidgetSearch.Text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        bool anyMatch = false;
        foreach (var button in WidgetEntries.Children.OfType<Button>())
        {
            var registration = (WidgetRegistration)button.Tag!;
            button.IsVisible = terms.All(registration.Matches);
            anyMatch |= button.IsVisible;
        }

        NoWidgetsFound.IsVisible = !anyMatch;
    }

    private void OnGalleryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return;

        if (e.Key == Key.Escape)
        {
            CloseGallery();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && WidgetSearch.IsFocused)
        {
            var firstMatch = WidgetEntries.Children.OfType<Button>().FirstOrDefault(button => button.IsVisible);
            firstMatch?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            e.Handled = true;
        }
    }

    private async Task AddEnemyAsync()
    {
        var editor = new EnemyStatBlockEditor(new EnemyStats(string.Empty, null, []), creating: true);
        var state = await editor.ShowDialog<EnemyStats?>(this);
        if (state != null)
            Board.AddEnemy(state);
        Board.Focus();
    }

    private async void OnEditEnemy(EnemyStatBlockObject enemy)
    {
        var editor = new EnemyStatBlockEditor(enemy.State, creating: false);
        var state = await editor.ShowDialog<EnemyStats?>(this);
        if (state != null)
            Board.EditEnemy(enemy, state);
        Board.Focus();
    }

    private async Task AddInitiativeTrackerAsync()
    {
        var editor = new InitiativeEditor(new InitiativeState([], null), creating: true);
        var state = await editor.ShowDialog<InitiativeState?>(this);
        if (state != null)
            Board.AddInitiativeTracker(state);
        Board.Focus();
    }

    private async void OnEditInitiative(InitiativeTrackerObject tracker)
    {
        var editor = new InitiativeEditor(tracker.State, creating: false);
        var state = await editor.ShowDialog<InitiativeState?>(this);
        if (state != null)
            Board.EditInitiative(tracker, state);
        Board.Focus();
    }

    private Task AddImageAsync() => AddImageAsync(isMini: false);

    private Task AddImageAsync(bool isMini) => RunFileActionAsync(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = isMini ? "Add portrait / mini" : "Add image",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG or JPEG image") { Patterns = ["*.png", "*.jpg", "*.jpeg"] }]
        });
        if (files.Count == 0)
            return;

        await using var stream = await files[0].OpenReadAsync();
        byte[] data = await BoardImage.ReadAsync(stream);
        if (isMini)
            Board.AddMini(data);
        else
            Board.AddImage(data);
    });

    private void AddNote() => OpenNoteEditor(Board.CreateNoteDraft(), isNew: true);

    private void OnEditNote(TextNoteObject note) => OpenNoteEditor(note, isNew: false);

    private void OpenNoteEditor(TextNoteObject note, bool isNew)
    {
        FinishNoteEdit(apply: true);
        Board.RevealNoteForEditing(note);
        var input = new TextBox
        {
            Text = note.Text,
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            PlaceholderText = "Write a Markdown note",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            CaretIndex = note.Text.Length
        };
        Avalonia.Automation.AutomationProperties.SetName(input, "Note Markdown source");
        Avalonia.Automation.AutomationProperties.SetHelpText(input, "Ctrl+Enter applies the edit. Escape cancels it.");
        ToolTip.SetTip(input, "Ctrl+Enter to apply · Esc to cancel");
        input.AddHandler(InputElement.KeyDownEvent, OnNoteEditorKeyDown, RoutingStrategies.Tunnel);
        input.LostFocus += (_, _) =>
        {
            if (_noteEdit?.Input == input)
                FinishNoteEdit(apply: true);
        };

        _noteEdit = new InlineNoteEdit(note, input, isNew);
        BoardSurface.Children.Add(input);
        PositionNoteEditor();
        input.Focus();
    }

    private void PositionNoteEditor()
    {
        if (_noteEdit is not { } edit)
            return;

        Rect bounds = Board.GetNoteScreenBounds(edit.Note);
        double width = Math.Min(Board.Bounds.Width, Math.Max(200, bounds.Width));
        double height = Math.Min(Board.Bounds.Height, Math.Max(90, bounds.Height));
        edit.Input.Margin = new Thickness(
            Math.Clamp(bounds.X, 0, Board.Bounds.Width - width),
            Math.Clamp(bounds.Y, 0, Board.Bounds.Height - height), 0, 0);
        edit.Input.Width = width;
        edit.Input.Height = height;
        edit.Input.FontSize = Math.Clamp(14 * edit.Note.LayoutScale * bounds.Width / edit.Note.Size.Width, 13, 30);
    }

    private void OnNoteEditorKeyDown(object? sender, KeyEventArgs e)
    {
        bool cancel = e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None;
        bool apply = e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control;
        if (!cancel && !apply)
            return;

        e.Handled = true;
        FinishNoteEdit(apply);
        Board.Focus();
    }

    private void FinishNoteEdit(bool apply)
    {
        if (_noteEdit is not { } edit)
            return;

        _noteEdit = null;
        string text = edit.Input.Text ?? string.Empty;
        BoardSurface.Children.Remove(edit.Input);

        if (!apply)
            return;

        if (edit.IsNew)
        {
            edit.Note.Text = text;
            Board.AddNote(edit.Note);
        }
        else
        {
            Board.EditNote(edit.Note, text);
        }
    }

    private void OnDeleteSelection(object? sender, RoutedEventArgs e) => Board.DeleteSelection();

    private async void OnNewBoard(object? sender, RoutedEventArgs e) => await RunFileActionAsync(async () =>
    {
        if (await ConfirmReplaceAsync())
            OpenDocument(BoardDocument.Empty, null);
    });

    private async void OnOpenBoard(object? sender, RoutedEventArgs e) => await RunFileActionAsync(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open board",
            FileTypeFilter = [BoardFileType],
            AllowMultiple = false
        });

        if (files.Count == 0)
            return;

        string path = GetLocalPath(files[0]);
        if (await ConfirmReplaceAsync())
            OpenDocument(await BoardDocument.ReadAsync(path), path);
    });

    private async void OnSaveBoard(object? sender, RoutedEventArgs e) =>
        await RunFileActionAsync(async () => { await SaveAsync(saveAs: false); });

    private async void OnSaveBoardAs(object? sender, RoutedEventArgs e) =>
        await RunFileActionAsync(async () => { await SaveAsync(saveAs: true); });

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closeConfirmed)
            return;

        FinishNoteEdit(apply: true);

        if (_fileActionRunning || Board.IsInteracting || IsDirty)
            e.Cancel = true;

        if (e.Cancel && IsDirty)
        {
            bool confirmed = false;
            await RunFileActionAsync(async () => { confirmed = await ConfirmReplaceAsync(); });
            if (confirmed)
            {
                _closeConfirmed = true;
                Close();
            }
        }
    }

    private async Task RunFileActionAsync(Func<Task> action)
    {
        if (_fileActionRunning || Board.IsInteracting)
            return;

        FinishNoteEdit(apply: true);
        _fileActionRunning = true;
        Editor.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            await ShowDialogAsync("Board file error", ex.Message, ("OK", FileChoice.Cancel));
        }
        finally
        {
            Editor.IsEnabled = true;
            _fileActionRunning = false;
            Board.Focus();
        }
    }

    private void OpenDocument(BoardDocument document, string? path)
    {
        Board.ReplaceDocument(document);
        if (StagePanel.IsVisible)
            RefreshStageList();
        _boardPath = path;
        _savedState = Board.DocumentState;
        UpdateTitle();
    }

    private async Task<bool> SaveAsync(bool saveAs)
    {
        string? path = _boardPath;
        if (path == null || saveAs)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save board",
                SuggestedFileName = path == null ? "Untitled.gmboard" : Path.GetFileName(path),
                DefaultExtension = "gmboard",
                FileTypeChoices = [BoardFileType],
                ShowOverwritePrompt = true
            });

            if (file == null)
                return false;

            path = GetLocalPath(file);
        }

        await Board.CaptureDocument().WriteAsync(path);
        _boardPath = path;
        _savedState = Board.DocumentState;
        UpdateTitle();
        return true;
    }

    private async Task<bool> ConfirmReplaceAsync()
    {
        if (!IsDirty)
            return true;

        var choice = await ShowDialogAsync("Unsaved board", "Save changes to the current board?",
            ("Save", FileChoice.Save), ("Discard", FileChoice.Discard), ("Cancel", FileChoice.Cancel));
        return choice == FileChoice.Discard || (choice == FileChoice.Save && await SaveAsync(saveAs: false));
    }

    private Task<FileChoice> ShowDialogAsync(string title, string message, params (string Label, FileChoice Choice)[] options)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = title,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    buttons
                }
            }
        };

        foreach (var (label, choice) in options)
        {
            var button = new Button { Content = label, IsCancel = choice == FileChoice.Cancel };
            button.Click += (_, _) => dialog.Close(choice);
            buttons.Children.Add(button);
        }

        return dialog.ShowDialog<FileChoice>(this);
    }

    private void UpdateTitle()
    {
        string name = _boardPath == null ? "Untitled" : Path.GetFileName(_boardPath);
        Title = $"{name}{(IsDirty ? "*" : "")} · GMStudio";
    }

    private static string GetLocalPath(IStorageFile file) => file.TryGetLocalPath()
        ?? throw new NotSupportedException("Choose a local file to open or save a board.");

    private enum FileChoice
    {
        Cancel,
        Save,
        Discard
    }
}


