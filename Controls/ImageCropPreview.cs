using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GMStudio.Models;

namespace GMStudio.Controls;

internal sealed class ImageCropPreview : Control
{
    private static readonly IBrush Surface = new SolidColorBrush(Color.Parse("#18181B"));
    private static readonly IBrush Veil = new SolidColorBrush(Color.FromArgb(156, 0, 0, 0));
    private static readonly IPen CropOutline = new Pen(Brushes.DeepSkyBlue, 2);
    private static readonly Cursor Crosshair = new(StandardCursorType.Cross);

    private readonly Bitmap _bitmap;
    private IPointer? _pointer;
    private Point _start;
    private ImageCrop? _beforeDrag;

    internal ImageCropPreview(Bitmap bitmap, ImageCrop initial)
    {
        _bitmap = bitmap;
        Selection = initial;
        ClipToBounds = true;
        Focusable = true;
        Cursor = Crosshair;
    }

    internal ImageCrop Selection { get; private set; }
    internal event Action? SelectionChanged;

    internal void Reset() => SetSelection(ImageCrop.Full(_bitmap.PixelSize));

    private Rect ImageBounds
    {
        get
        {
            PixelSize pixels = _bitmap.PixelSize;
            double scale = Math.Min(Bounds.Width / pixels.Width, Bounds.Height / pixels.Height);
            var size = new Size(pixels.Width * scale, pixels.Height * scale);
            return new Rect((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2,
                size.Width, size.Height);
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Surface, new Rect(Bounds.Size));
        Rect image = ImageBounds;
        if (image.Width <= 0 || image.Height <= 0)
            return;

        context.DrawImage(_bitmap, image);
        Rect crop = Selection.MapTo(image, _bitmap.PixelSize);
        if (Selection != ImageCrop.Full(_bitmap.PixelSize))
        {
            context.FillRectangle(Veil, image);
            context.DrawImage(_bitmap, Selection.SourceBounds(_bitmap), crop);
        }

        Rect outline = crop.Width > 2 && crop.Height > 2 ? crop.Deflate(new Thickness(1)) : crop;
        context.DrawRectangle(null, CropOutline, outline);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (_pointer != null || point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed
            || !ImageBounds.Contains(point.Position))
            return;

        Focus();
        _beforeDrag = Selection;
        _start = point.Position;
        _pointer = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer != _pointer)
            return;

        UpdateDrag(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var point = e.GetCurrentPoint(this);
        if (e.Pointer != _pointer || point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
            return;

        UpdateDrag(point.Position);
        _pointer = null;
        _beforeDrag = null;
        if (e.Pointer.Captured == this)
            e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer != _pointer)
            return;

        _pointer = null;
        if (_beforeDrag is { } previous)
            SetSelection(previous);
        _beforeDrag = null;
    }

    private void UpdateDrag(Point point)
    {
        Rect image = ImageBounds;
        if (image.Width <= 0 || image.Height <= 0)
            return;

        var delta = point - _start;
        if (Math.Abs(delta.X) < 2 || Math.Abs(delta.Y) < 2)
        {
            if (_beforeDrag is { } previous)
                SetSelection(previous);
            return;
        }

        SetSelection(ImageCrop.FromDrag(_start, point, image, _bitmap.PixelSize));
    }

    private void SetSelection(ImageCrop crop)
    {
        if (Selection == crop)
            return;

        Selection = crop;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }
}
