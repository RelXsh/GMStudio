using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace GMStudio.Controls;

[Flags]
internal enum NoteTextStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Code = 4,
    Link = 8
}

internal sealed record NoteTextSpan(int Start, int Length, NoteTextStyle Style);
internal sealed record NoteParagraph(string Text, NoteTextSpan[] Spans, int Heading = 0,
    int Indent = 0, bool Quote = false, bool Code = false, bool Rule = false, bool Compact = false);

internal static class NoteMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    internal static IReadOnlyList<NoteParagraph> Parse(string source)
    {
        var paragraphs = new List<NoteParagraph>();
        AppendBlocks(Markdig.Markdown.Parse(source, Pipeline), source, paragraphs);
        return paragraphs;
    }

    private static void AppendBlocks(ContainerBlock container, string source, List<NoteParagraph> output,
        int indent = 0, bool quote = false, string? marker = null)
    {
        foreach (var block in container)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    output.Add(CreateParagraph(heading.Inline, heading.Level, indent, quote, marker));
                    break;
                case ParagraphBlock paragraph:
                    output.Add(CreateParagraph(paragraph.Inline, 0, indent, quote, marker));
                    break;
                case QuoteBlock quoted:
                    AppendBlocks(quoted, source, output, indent + 1, quote: true);
                    break;
                case ListBlock list:
                    long number = long.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture,
                        out long start) ? start : 1;
                    foreach (var item in list)
                    {
                        if (item is ListItemBlock entry)
                        {
                            string bullet = list.IsOrdered ? $"{number++}. " : "• ";
                            AppendBlocks(entry, source, output, indent + 1, quote, bullet);
                        }
                    }
                    break;
                case CodeBlock code:
                    output.Add(new NoteParagraph(code.Lines.ToString(), [], Indent: indent, Quote: quote, Code: true));
                    break;
                case ThematicBreakBlock:
                    output.Add(new NoteParagraph(string.Empty, [], Indent: indent, Quote: quote, Rule: true));
                    break;
                default:
                    if (block.Span.Start >= 0 && block.Span.End >= block.Span.Start && block.Span.End < source.Length)
                        output.Add(new NoteParagraph(source[block.Span.Start..(block.Span.End + 1)], [],
                            Indent: indent, Quote: quote));
                    break;
            }

            marker = null;
        }
    }

    private static NoteParagraph CreateParagraph(ContainerInline? content, int heading, int indent, bool quote, string? marker)
    {
        var text = new StringBuilder(marker);
        var spans = new List<NoteTextSpan>();
        if (content != null)
            AppendInline(content, NoteTextStyle.None, text, spans);

        return new NoteParagraph(text.ToString(), spans.ToArray(), heading, indent, quote, Compact: marker != null);
    }

    private static void AppendInline(Inline inline, NoteTextStyle style, StringBuilder text, List<NoteTextSpan> spans)
    {
        void Write(string value, NoteTextStyle runStyle)
        {
            if (value.Length == 0)
                return;
            if (runStyle != NoteTextStyle.None)
                spans.Add(new NoteTextSpan(text.Length, value.Length, runStyle));
            text.Append(value);
        }

        switch (inline)
        {
            case LiteralInline literal:
                Write(literal.Content.ToString(), style);
                break;
            case LineBreakInline:
                Write("\n", style);
                break;
            case CodeInline code:
                Write(code.Content, style | NoteTextStyle.Code);
                break;
            case HtmlEntityInline entity:
                Write(entity.Transcoded.ToString(), style);
                break;
            case AutolinkInline autoLink:
                Write(autoLink.Url, style | NoteTextStyle.Link);
                break;
            case EmphasisInline emphasis:
                var weight = emphasis.DelimiterCount == 2 ? NoteTextStyle.Bold : NoteTextStyle.Italic;
                foreach (var child in emphasis)
                    AppendInline(child, style | weight, text, spans);
                break;
            case LinkInline link:
                if (link.IsImage && link.FirstChild == null)
                    Write("[Image]", style);
                foreach (var child in link)
                    AppendInline(child, link.IsImage ? style : style | NoteTextStyle.Link, text, spans);
                break;
            case ContainerInline container:
                foreach (var child in container)
                    AppendInline(child, style, text, spans);
                break;
        }
    }
}
