using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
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

    private bool IsDirty => Board.DocumentState != _savedState;

    public MainWindow()
    {
        InitializeComponent();
        _savedState = Board.DocumentState;
        Board.DocumentChanged += (_, _) => UpdateTitle();
        Board.EditNoteRequested += OnEditNote;
        Board.EditInitiativeRequested += OnEditInitiative;
        UpdateTitle();
    }

    private void OnAddRectangle(object? sender, RoutedEventArgs e) => Board.AddRectangle();

    private async void OnAddInitiativeTracker(object? sender, RoutedEventArgs e)
    {
        if (Board.IsInteracting)
            return;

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

    private async void OnAddImage(object? sender, RoutedEventArgs e) => await RunFileActionAsync(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add image",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG or JPEG image") { Patterns = ["*.png", "*.jpg", "*.jpeg"] }]
        });
        if (files.Count == 0)
            return;

        await using var stream = await files[0].OpenReadAsync();
        Board.AddImage(await ImageObject.ReadAsync(stream));
    });

    private async void OnAddNote(object? sender, RoutedEventArgs e)
    {
        if (Board.IsInteracting)
            return;

        string? text = await ShowNoteEditorAsync("Add note", string.Empty);
        if (text != null)
            Board.AddNote(text);
        Board.Focus();
    }

    private async void OnEditNote(TextNoteObject note)
    {
        string? text = await ShowNoteEditorAsync("Edit note", note.Text);
        if (text != null)
            Board.EditNote(note, text);
        Board.Focus();
    }

    private Task<string?> ShowNoteEditorAsync(string title, string text)
    {
        var input = new TextBox
        {
            Text = text,
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            PlaceholderText = "Note text"
        };
        var apply = new Button { Content = title == "Add note" ? "Add" : "Apply" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { apply, cancel }
        };
        DockPanel.SetDock(buttons, Dock.Bottom);

        var dialog = new Window
        {
            Title = title,
            Width = 480,
            Height = 320,
            MinWidth = 340,
            MinHeight = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel
            {
                Margin = new Thickness(16),
                Children = { buttons, input }
            }
        };
        dialog.Opened += (_, _) => input.Focus();
        apply.Click += (_, _) => dialog.Close(input.Text ?? string.Empty);
        cancel.Click += (_, _) => dialog.Close(null);
        return dialog.ShowDialog<string?>(this);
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


