using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GMStudio.Models;

namespace GMStudio.Views;

internal sealed class EnemyStatBlockEditor : Window
{
    private sealed record PropertyRow(TextBox Name, TextBox Value, Grid Panel, Button Up, Button Down);

    private readonly TextBox _name = new() { PlaceholderText = "Enemy name" };
    private readonly Image _preview = new() { Width = 60, Height = 60, Stretch = Stretch.UniformToFill };
    private readonly StackPanel _properties = new() { Spacing = 6 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly List<PropertyRow> _rows = [];
    private BoardImage? _portrait;

    internal EnemyStatBlockEditor(EnemyStats state, bool creating)
    {
        Title = creating ? "Add enemy stat block" : "Edit enemy stat block";
        Width = 600;
        Height = 440;
        MinWidth = 460;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _name.Text = state.Name;
        var portrait = new Button { Content = "Choose portrait…" };
        var removePortrait = new Button { Content = "Remove portrait" };
        void SetPortrait(BoardImage? image)
        {
            _portrait = image;
            _preview.Source = image?.Bitmap;
            removePortrait.IsEnabled = image != null;
        }
        SetPortrait(state.Portrait);
        portrait.Click += async (_, _) =>
        {
            portrait.IsEnabled = false;
            try
            {
                var image = await PickPortraitAsync();
                if (image != null)
                {
                    _error.Text = null;
                    SetPortrait(image);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                _error.Text = ex.Message;
            }
            finally
            {
                portrait.IsEnabled = true;
            }
        };
        removePortrait.Click += (_, _) => SetPortrait(null);
        var header = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                _name,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children =
                    {
                        new Border { Width = 60, Height = 60, Background = Brushes.DimGray, ClipToBounds = true, Child = _preview },
                        portrait, removePortrait
                    }
                },
                new TextBlock { Text = "Properties" }
            }
        };
        DockPanel.SetDock(header, Dock.Top);

        var add = new Button { Content = "Add property" };
        var apply = new Button { Content = creating ? "Add stat block" : "Apply" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        add.Click += (_, _) => AddProperty(new EnemyProperty(string.Empty, string.Empty)).Name.Focus();
        apply.Click += (_, _) => Apply();
        cancel.Click += (_, _) => Close(null);
        var footer = new StackPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            Spacing = 8,
            Children =
            {
                _error,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, apply, cancel } }
            }
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { header, footer, new ScrollViewer { Content = _properties } }
        };

        foreach (var property in state.Properties)
            AddProperty(property);
        Opened += (_, _) => _name.Focus();
    }

    private async Task<BoardImage?> PickPortraitAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose enemy portrait",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG or JPEG image") { Patterns = ["*.png", "*.jpg", "*.jpeg"] }]
        });
        if (files.Count == 0)
            return null;

        await using var stream = await files[0].OpenReadAsync();
        return new BoardImage(await BoardImage.ReadAsync(stream));
    }

    private PropertyRow AddProperty(EnemyProperty property)
    {
        var name = new TextBox { Text = property.Name, PlaceholderText = "Property name", Margin = new Thickness(0, 0, 6, 0) };
        var value = new TextBox { Text = property.Value, PlaceholderText = "Value", Margin = new Thickness(0, 0, 6, 0) };
        var up = CreateRowButton("↑", "Move property up");
        var down = CreateRowButton("↓", "Move property down");
        var remove = CreateRowButton("×", "Remove property");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { up, down, remove } };
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,120"), Children = { name, value, actions } };
        Grid.SetColumn(value, 1);
        Grid.SetColumn(actions, 2);

        var row = new PropertyRow(name, value, panel, up, down);
        up.Click += (_, _) => MoveProperty(row, -1);
        down.Click += (_, _) => MoveProperty(row, 1);
        remove.Click += (_, _) =>
        {
            _rows.Remove(row);
            _properties.Children.Remove(panel);
            UpdateMoveButtons();
        };
        _rows.Add(row);
        _properties.Children.Add(panel);
        UpdateMoveButtons();
        return row;
    }

    private static Button CreateRowButton(string content, string label)
    {
        var button = new Button { Content = content };
        ToolTip.SetTip(button, label);
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private void MoveProperty(PropertyRow row, int direction)
    {
        int from = _rows.IndexOf(row);
        int to = from + direction;
        if (to < 0 || to >= _rows.Count)
            return;

        _rows.RemoveAt(from);
        _rows.Insert(to, row);
        _properties.Children.Move(from, to);
        UpdateMoveButtons();
        row.Name.Focus();
    }

    private void UpdateMoveButtons()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Up.IsEnabled = i > 0;
            _rows[i].Down.IsEnabled = i < _rows.Count - 1;
        }
    }

    private void Apply()
    {
        string name = _name.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            _error.Text = "Enter an enemy name.";
            _name.Focus();
            return;
        }

        var properties = new List<EnemyProperty>(_rows.Count);
        foreach (var row in _rows)
        {
            string key = row.Name.Text?.Trim() ?? string.Empty;
            string value = row.Value.Text ?? string.Empty;
            if (key.Length == 0 && value.Length == 0)
                continue;
            if (key.Length == 0)
            {
                _error.Text = "Enter a name for this property.";
                row.Name.Focus();
                return;
            }

            properties.Add(new EnemyProperty(key, value));
        }

        Close(new EnemyStats(name, _portrait, properties.ToArray()));
    }
}
