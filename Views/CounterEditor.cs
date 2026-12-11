using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GMStudio.Models;

namespace GMStudio.Views;

internal sealed class CounterEditor : Window
{
    internal CounterEditor(CounterState state, bool valueOnly)
    {
        Title = valueOnly ? "Set counter value" : "Edit counter";
        Width = valueOnly ? 340 : 480;
        Height = valueOnly ? 175 : 620;
        MinHeight = valueOnly ? 175 : 380;
        MinWidth = 330;
        CanResize = !valueOnly;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var fields = new StackPanel { Spacing = 7 };
        TextBox Input(string label, string? text, string? placeholder = null)
        {
            var box = new TextBox { Text = text, PlaceholderText = placeholder };
            fields.Children.Add(new TextBlock { Text = label });
            fields.Children.Add(box);
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            return box;
        }

        TextBox? name = valueOnly ? null : Input("Title", state.Title);
        var current = Input("Current value", state.Current.ToString(CultureInfo.CurrentCulture));
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var apply = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close(null);

        void Report(string message)
        {
            error.Text = message;
            error.IsVisible = true;
        }

        if (valueOnly)
        {
            apply.Click += (_, _) =>
            {
                if (ReadNumber(current, out long value))
                    Close(state.WithValue(value));
                else
                    Report("Enter a whole number.");
            };
        }
        else
        {
            var minimum = Input("Minimum", state.Minimum.ToString(CultureInfo.CurrentCulture));
            var maximum = Input("Maximum", state.Maximum.ToString(CultureInfo.CurrentCulture));
            var step = Input("Step", state.Step.ToString(CultureInfo.CurrentCulture));
            var reset = Input("Reset value", state.ResetValue.ToString(CultureInfo.CurrentCulture));
            var accent = new RgbColorPicker(Color.FromUInt32(state.Accent), "Accent color");
            fields.Children.Add(new TextBlock { Text = "Accent color" });
            fields.Children.Add(accent);
            var mode = new ComboBox
            {
                ItemsSource = new[] { "Numerical counter", "Progress bar", "Progress clock" },
                SelectedIndex = (int)state.Mode,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            fields.Children.Add(new TextBlock { Text = "Display mode" });
            fields.Children.Add(mode);
            var segments = Input("Clock segments (1–60)", state.Segments?.ToString(CultureInfo.CurrentCulture), "Automatic");
            var enforceMin = new CheckBox { Content = "Enforce minimum", IsChecked = state.EnforceMinimum };
            var enforceMax = new CheckBox { Content = "Enforce maximum", IsChecked = state.EnforceMaximum };
            var showMax = new CheckBox { Content = "Show maximum in numerical mode", IsChecked = state.ShowMaximum };
            fields.Children.Add(enforceMin);
            fields.Children.Add(enforceMax);
            fields.Children.Add(showMax);

            apply.Click += (_, _) =>
            {
                if (name?.Text?.Trim() is not { Length: > 0 } title)
                {
                    Report("Enter a title.");
                    return;
                }
                if (!ReadNumber(current, out long value) || !ReadNumber(minimum, out long min)
                    || !ReadNumber(maximum, out long max) || !ReadNumber(step, out long increment)
                    || !ReadNumber(reset, out long resetValue) || min > max || increment <= 0)
                {
                    Report("Use whole numbers, a minimum no greater than the maximum, and a positive step.");
                    return;
                }
                if (!accent.TryGetColor(out var color))
                {
                    Report("Enter a color name or a hex color such as #62C3AD.");
                    return;
                }
                int? segmentCount = null;
                if (!string.IsNullOrWhiteSpace(segments.Text))
                {
                    if (!ReadNumber(segments, out long count) || count is < 1 or > CounterState.MaximumSegments)
                    {
                        Report("Leave clock segments blank for automatic, or enter 1–60.");
                        return;
                    }
                    segmentCount = (int)count;
                }

                var next = new CounterState(title, value, min, max, increment, resetValue, color.ToUInt32(),
                    (CounterDisplayMode)mode.SelectedIndex, enforceMin.IsChecked == true,
                    enforceMax.IsChecked == true, showMax.IsChecked == true, segmentCount);
                Close(next with { Current = next.Bound(value), ResetValue = next.Bound(resetValue) });
            };
        }

        var footer = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 10, 0, 0),
            Children =
            {
                error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { apply, cancel }
                }
            }
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(16), Children = { footer, new ScrollViewer { Content = fields } }
        };
        Opened += (_, _) => { (name ?? current).Focus(); (name ?? current).SelectAll(); };
    }

    private static bool ReadNumber(TextBox field, out long value) =>
        long.TryParse(field.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value);
}
