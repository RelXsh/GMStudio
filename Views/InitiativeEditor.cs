using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using GMStudio.Models;

namespace GMStudio.Views;

internal sealed class InitiativeEditor : Window
{
    private sealed record Row(Guid Id, TextBox Name, TextBox Initiative, Grid Panel, Button Up, Button Down);

    private readonly List<Row> _rows = [];
    private readonly StackPanel _roster = new() { Spacing = 6 };
    private readonly TextBlock _error = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Guid? _activeId;

    internal InitiativeEditor(InitiativeState state, bool creating)
    {
        _activeId = state.ActiveId;
        Title = creating ? "Add initiative tracker" : "Edit initiative roster";
        Width = 570;
        Height = 410;
        MinWidth = 440;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var add = new Button { Content = "Add combatant" };
        var apply = new Button { Content = creating ? "Add tracker" : "Apply" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        add.Click += (_, _) => AddRow(new InitiativeEntry(Guid.NewGuid(), string.Empty, null)).Name.Focus();
        apply.Click += (_, _) => Apply();
        cancel.Click += (_, _) => Close(null);

        var footer = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children =
            {
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children = { add, apply, cancel }
                }
            }
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        var headers = new Grid { ColumnDefinitions = new ColumnDefinitions("*,95,120"), Margin = new Thickness(0, 0, 0, 8) };
        headers.Children.Add(new TextBlock { Text = "Combatant" });
        var initiativeHeader = new TextBlock { Text = "Initiative" };
        Grid.SetColumn(initiativeHeader, 1);
        headers.Children.Add(initiativeHeader);
        DockPanel.SetDock(headers, Dock.Top);
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { footer, headers, new ScrollViewer { Content = _roster } }
        };

        foreach (var entry in state.Entries)
            AddRow(entry);

        if (creating && _rows.Count == 0)
            AddRow(new InitiativeEntry(Guid.NewGuid(), string.Empty, null));
        Opened += (_, _) => _rows.FirstOrDefault()?.Name.Focus();
    }

    private Row AddRow(InitiativeEntry entry)
    {
        var name = new TextBox { Text = entry.Name, PlaceholderText = "Name", Margin = new Thickness(0, 0, 6, 0) };
        var initiative = new TextBox
        {
            Text = entry.Initiative?.ToString(CultureInfo.CurrentCulture),
            PlaceholderText = "—",
            Margin = new Thickness(0, 0, 6, 0)
        };
        var up = new Button { Content = "↑" };
        var down = new Button { Content = "↓" };
        var remove = new Button { Content = "×" };
        ToolTip.SetTip(up, "Move up");
        ToolTip.SetTip(down, "Move down");
        ToolTip.SetTip(remove, "Remove combatant");
        Avalonia.Automation.AutomationProperties.SetName(up, "Move up");
        Avalonia.Automation.AutomationProperties.SetName(down, "Move down");
        Avalonia.Automation.AutomationProperties.SetName(remove, "Remove combatant");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { up, down, remove } };
        var panel = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,95,120"),
            Children = { name, initiative, actions }
        };
        Grid.SetColumn(initiative, 1);
        Grid.SetColumn(actions, 2);

        var row = new Row(entry.Id, name, initiative, panel, up, down);
        up.Click += (_, _) => MoveRow(row, -1);
        down.Click += (_, _) => MoveRow(row, 1);
        remove.Click += (_, _) =>
        {
            _rows.Remove(row);
            _roster.Children.Remove(panel);
            UpdateMoveButtons();
        };
        _rows.Add(row);
        _roster.Children.Add(panel);
        UpdateMoveButtons();
        return row;
    }

    private void MoveRow(Row row, int direction)
    {
        int from = _rows.IndexOf(row);
        int to = from + direction;
        if (to < 0 || to >= _rows.Count)
            return;

        _rows.RemoveAt(from);
        _rows.Insert(to, row);
        _roster.Children.Move(from, to);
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
        var entries = new List<InitiativeEntry>(_rows.Count);
        foreach (var row in _rows)
        {
            string name = row.Name.Text?.Trim() ?? string.Empty;
            string number = row.Initiative.Text?.Trim() ?? string.Empty;
            if (name.Length == 0 && number.Length == 0)
                continue;

            if (name.Length == 0)
            {
                _error.Text = "Enter a name for this combatant.";
                row.Name.Focus();
                return;
            }

            int? initiative = null;
            if (number.Length > 0)
            {
                if (!int.TryParse(number, NumberStyles.Integer, CultureInfo.CurrentCulture, out int value))
                {
                    _error.Text = "Enter a whole number or leave initiative blank.";
                    row.Initiative.Focus();
                    return;
                }

                initiative = value;
            }

            entries.Add(new InitiativeEntry(row.Id, name, initiative));
        }

        Guid? active = entries.Any(entry => entry.Id == _activeId) ? _activeId : null;
        Close(new InitiativeState(entries.ToArray(), active));
    }
}
