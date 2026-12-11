using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GMStudio.Views;

internal sealed class RgbColorPicker : StackPanel
{
    private readonly TextBox _hex;
    private readonly Border _swatch = new() { Width = 32, CornerRadius = new CornerRadius(4) };
    private readonly Slider[] _channels = new Slider[3];
    private readonly TextBlock[] _values = new TextBlock[3];
    private Color _color;
    private bool _updating;

    internal RgbColorPicker(Color initial, string label)
    {
        Spacing = 3;
        _hex = new TextBox { Text = initial.ToString() };
        Avalonia.Automation.AutomationProperties.SetName(_hex, label);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,40"), Children = { _hex, _swatch } };
        Grid.SetColumn(_swatch, 1);
        _swatch.HorizontalAlignment = HorizontalAlignment.Right;
        Children.Add(header);

        string[] names = ["Red", "Green", "Blue"];
        for (int i = 0; i < names.Length; i++)
        {
            var slider = new Slider { Minimum = 0, Maximum = 255, SmallChange = 1, LargeChange = 16,
                TickFrequency = 1, IsSnapToTickEnabled = true };
            Avalonia.Automation.AutomationProperties.SetName(slider, $"{label} {names[i]}");
            var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
            _channels[i] = slider;
            _values[i] = value;
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("52,*,36"),
                Children = { new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center }, slider, value }
            };
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(value, 2);
            Children.Add(row);
            slider.ValueChanged += (_, _) => ReadSliders();
        }

        _hex.TextChanged += (_, _) =>
        {
            if (!_updating && TryGetColor(out var color))
                SetColor(color, updateHex: false);
        };
        SetColor(initial, updateHex: false);
    }

    internal bool TryGetColor(out Color color) => Color.TryParse(_hex.Text?.Trim() ?? "", out color);

    internal void FocusColorInput() => _hex.Focus();

    private void ReadSliders()
    {
        if (_updating)
            return;

        SetColor(Color.FromArgb(_color.A, Channel(0), Channel(1), Channel(2)), updateHex: true);
    }

    private byte Channel(int index) => (byte)Math.Round(_channels[index].Value);

    private void SetColor(Color color, bool updateHex)
    {
        _updating = true;
        _color = color;
        _swatch.Background = new SolidColorBrush(color);
        _channels[0].Value = color.R;
        _channels[1].Value = color.G;
        _channels[2].Value = color.B;
        for (int i = 0; i < _values.Length; i++)
            _values[i].Text = Channel(i).ToString();
        if (updateHex)
            _hex.Text = color.ToString();
        _updating = false;
    }
}
