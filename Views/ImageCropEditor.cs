using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GMStudio.Controls;
using GMStudio.Models;

namespace GMStudio.Views;

internal sealed class ImageCropEditor : Window
{
    private readonly ImageCropPreview _preview;

    internal ImageCropEditor(ImageObject image)
    {
        Title = "Crop image";
        Width = 720;
        Height = 530;
        MinWidth = 460;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _preview = new ImageCropPreview(image.Bitmap, image.VisiblePixels);
        Avalonia.Automation.AutomationProperties.SetName(_preview, "Image crop preview");
        var dimensions = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var reset = new Button { Content = "Reset crop" };
        var apply = new Button { Content = "Apply crop", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };

        void UpdateDimensions()
        {
            var crop = _preview.Selection;
            dimensions.Text = $"{crop.Width} × {crop.Height} px";
            reset.IsEnabled = crop != ImageCrop.Full(image.Bitmap.PixelSize);
        }

        _preview.SelectionChanged += UpdateDimensions;
        UpdateDimensions();
        reset.Click += (_, _) => _preview.Reset();
        apply.Click += (_, _) => Close(true);
        cancel.Click += (_, _) => Close(false);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { reset, apply, cancel }
        };
        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, 12, 0, 0),
            Children = { dimensions, actions }
        };
        Grid.SetColumn(actions, 1);
        DockPanel.SetDock(footer, Dock.Bottom);

        var instructions = new TextBlock
        {
            Text = "Drag a rectangle around the part of the image you want to keep.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(instructions, Dock.Top);
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { instructions, footer, _preview }
        };
    }

    internal ImageCrop Crop => _preview.Selection;
}
