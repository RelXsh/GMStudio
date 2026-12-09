using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using GMStudio.Models;

namespace GMStudio.Views;

public partial class MainWindow
{
    private sealed record StageEntry(StageObject Stage, StageStyle Style);
    private StageEntry[] _shownStages = [];

    private static int? StageNumber(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad0 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => null
    };

    private void OnToggleStagePanel(object? sender, RoutedEventArgs e)
    {
        StagePanel.IsVisible = !StagePanel.IsVisible;
        if (StagePanel.IsVisible)
        {
            WidgetGallery.IsVisible = false;
            AudioPanel.IsVisible = false;
            RefreshStageList();
        }

        Board.Focus();
    }

    private void OnFitBoard(object? sender, RoutedEventArgs e)
    {
        Board.FitBoard();
        Board.Focus();
    }

    private void RefreshStageList()
    {
        var entries = Board.Stages.Select(stage => new StageEntry(stage, stage.Style))
            .OrderBy(entry => entry.Style.Hotkey ?? 10)
            .ThenBy(entry => entry.Style.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        if (_shownStages.SequenceEqual(entries))
            return;

        _shownStages = entries;
        StageEntries.Children.Clear();
        NoStages.IsVisible = entries.Length == 0;
        foreach (var entry in entries)
        {
            var title = new TextBlock { Text = entry.Style.Title, TextTrimming = TextTrimming.CharacterEllipsis };
            string shortcut = entry.Style.Hotkey?.ToString() ?? "—";
            var badge = new TextBlock { Text = shortcut, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(badge, 1);
            var button = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { title, badge } }
            };
            string help = entry.Style.Hotkey is int number
                ? $"{entry.Style.Title} · {number} to jump, Shift+{number} to peek"
                : $"{entry.Style.Title} · No shortcut";
            ToolTip.SetTip(button, help);
            Avalonia.Automation.AutomationProperties.SetName(button, help);
            button.Click += (_, _) =>
            {
                Board.JumpToStage(entry.Stage);
                Board.Focus();
            };
            StageEntries.Children.Add(button);
        }
    }

    private void OnStageKeyUp(object? sender, KeyEventArgs e)
    {
        if (StageNumber(e.Key) is int number)
            e.Handled |= Board.ReleaseStageNumber(number);
        else if (e.Key is Key.LeftShift or Key.RightShift)
            e.Handled |= Board.ReleaseStageShift();
    }

    private async Task EditStageAsync(StageObject? stage)
    {
        var current = stage?.Style ?? StageObject.DefaultStyle;
        var title = new TextBox { Text = current.Title };
        var color = new TextBox { Text = Color.FromUInt32(current.Color).ToString() };
        var hotkey = new ComboBox
        {
            ItemsSource = new[] { "None", "1", "2", "3", "4", "5", "6", "7", "8", "9" },
            SelectedIndex = current.Hotkey ?? 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var apply = new Button { Content = stage == null ? "Add stage" : "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { apply, cancel }
        };
        var dialog = new Window
        {
            Title = stage == null ? "Add stage" : "Edit stage",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Title" }, title,
                    new TextBlock { Text = "Color" }, color,
                    new TextBlock { Text = "Navigation number" }, hotkey,
                    error, buttons
                }
            }
        };
        void ShowError(string message)
        {
            error.Text = message;
            error.IsVisible = true;
        }

        dialog.Opened += (_, _) => { title.Focus(); title.SelectAll(); };
        cancel.Click += (_, _) => dialog.Close(null);
        apply.Click += (_, _) =>
        {
            string? name = title.Text?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                ShowError("Enter a stage title.");
                title.Focus();
                return;
            }

            if (!Color.TryParse(color.Text?.Trim() ?? string.Empty, out var selectedColor))
            {
                ShowError("Enter a color name or a hex color such as #6587CC.");
                color.Focus();
                return;
            }

            int? number = hotkey.SelectedIndex > 0 ? hotkey.SelectedIndex : null;
            if (number is int value && !Board.IsStageHotkeyAvailable(value, stage))
            {
                ShowError($"Navigation number {value} is already assigned.");
                hotkey.Focus();
                return;
            }

            dialog.Close(new StageStyle(name, selectedColor.ToUInt32(), number));
        };

        var style = await dialog.ShowDialog<StageStyle?>(this);
        if (style != null)
        {
            if (stage == null)
                Board.AddStage(style);
            else
                Board.EditStage(stage, style);
        }

        Board.Focus();
    }
}
