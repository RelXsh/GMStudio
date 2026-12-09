using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using GMStudio.Models;

namespace GMStudio.Controls;

internal sealed class MarkdownNoteRenderer
{
    private sealed record CachedNote(string Source, IReadOnlyList<NoteParagraph> Paragraphs);
    private readonly ConditionalWeakTable<TextNoteObject, CachedNote> _cache = new();

    private static readonly IBrush Background = new SolidColorBrush(Color.Parse("#FFF0BC"));
    private static readonly IBrush Foreground = new SolidColorBrush(Color.Parse("#292317"));
    private static readonly IBrush CodeBackground = new SolidColorBrush(Color.Parse("#EBDDAD"));
    private static readonly IBrush LinkForeground = new SolidColorBrush(Color.Parse("#31568A"));
    private static readonly IBrush RuleBrush = new SolidColorBrush(Color.Parse("#99854C"));
    private static readonly FontFamily Monospace = new("Consolas, Courier New");

    internal void Draw(DrawingContext context, TextNoteObject note, Rect bounds, double scale)
    {
        context.DrawRectangle(Background, null, bounds);
        Rect content = bounds.Deflate(new Thickness(10 * scale));
        if (note.Text.Length == 0 || content.Width <= 0 || content.Height <= 0)
            return;

        if (!_cache.TryGetValue(note, out var cached) || cached.Source != note.Text)
        {
            cached = new CachedNote(note.Text, NoteMarkdown.Parse(note.Text));
            _cache.Remove(note);
            _cache.Add(note, cached);
        }

        using var clip = context.PushClip(content);
        double y = content.Y;
        var line = new Pen(RuleBrush, scale);
        foreach (var paragraph in cached.Paragraphs)
        {
            if (y >= content.Bottom)
                break;

            double indent = Math.Min(paragraph.Indent * 13 * scale, content.Width / 2);
            double x = content.X + indent;
            double width = content.Width - indent;
            if (paragraph.Rule)
            {
                context.DrawLine(line, new Point(x, y + 4 * scale), new Point(content.Right, y + 4 * scale));
                y += 12 * scale;
                continue;
            }

            double padding = paragraph.Code ? 4 * scale : 0;
            double height = content.Bottom - y - 2 * padding;
            if (height <= 0 || width <= 2 * padding)
                break;

            double fontSize = (paragraph.Heading switch { 1 => 21, 2 => 18, > 2 => 16, _ => 14 }) * scale;
            var typeface = GetTypeface(paragraph, NoteTextStyle.None);
            var spans = new List<ValueSpan<TextRunProperties>>(paragraph.Spans.Length);
            foreach (var span in paragraph.Spans)
            {
                bool link = span.Style.HasFlag(NoteTextStyle.Link);
                var properties = new GenericTextRunProperties(GetTypeface(paragraph, span.Style), fontSize,
                    textDecorations: link ? TextDecorations.Underline : null,
                    foregroundBrush: link ? LinkForeground : Foreground,
                    backgroundBrush: span.Style.HasFlag(NoteTextStyle.Code) ? CodeBackground : null);
                spans.Add(new ValueSpan<TextRunProperties>(span.Start, span.Length, properties));
            }

            using var layout = new TextLayout(paragraph.Text, typeface, fontSize, Foreground,
                textWrapping: TextWrapping.Wrap, textTrimming: TextTrimming.CharacterEllipsis,
                maxWidth: width - 2 * padding, maxHeight: height, textStyleOverrides: spans);
            double blockHeight = layout.Height + 2 * padding;
            if (paragraph.Code)
                context.DrawRectangle(CodeBackground, null, new Rect(x, y, width, blockHeight));
            if (paragraph.Quote)
                context.DrawLine(line, new Point(x - 5 * scale, y), new Point(x - 5 * scale, y + blockHeight));
            layout.Draw(context, new Point(x + padding, y + padding));
            y += blockHeight + (paragraph.Compact ? 2 : 5) * scale;
        }
    }

    private static Typeface GetTypeface(NoteParagraph paragraph, NoteTextStyle style) => new(
        paragraph.Code || style.HasFlag(NoteTextStyle.Code) ? Monospace : Typeface.Default.FontFamily,
        style.HasFlag(NoteTextStyle.Italic) ? FontStyle.Italic : FontStyle.Normal,
        paragraph.Heading > 0 || style.HasFlag(NoteTextStyle.Bold) ? FontWeight.Bold : FontWeight.Normal);
}
