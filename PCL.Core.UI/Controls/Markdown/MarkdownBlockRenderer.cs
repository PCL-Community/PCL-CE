using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using static PCL.Core.UI.Controls.Markdown.MarkdownStyles;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed class MarkdownBlockRenderer(MarkdownView view, string? repository)
{
    private readonly MarkdownInlineRenderer _inline = new(view, repository);

    public Control Render(MarkdownDocument document)
    {
        return Blocks(document);
    }

    private static SelectableTextBlock Label(string text, string color = "ColorBrush2")
    {
        var label = new SelectableTextBlock
        {
            Text = text,
            IsTabStop = false,
            FontSize = BodySize,
            LineHeight = BodyLineHeight,
            FontWeight = FontWeight.Medium,
            TextWrapping = TextWrapping.Wrap
        };
        BindResource(label, TextBlock.ForegroundProperty, color);
        BindResource(
            label,
            SelectableTextBlock.SelectionBrushProperty,
            "ColorBrushTextBoxSelection");
        return label;
    }

    private StackPanel Blocks(IEnumerable<Block> blocks, int spacing = 10)
    {
        var panel = new StackPanel();
        var afterHeading = false;
        foreach (var block in blocks)
        {
            var child = block switch
            {
                HeadingBlock heading => Heading(heading),
                ParagraphBlock { Inline: { } content } => _inline.Render(content),
                ThematicBreakBlock => Rule(),
                CodeBlock code => new MarkdownCodeBlock(
                    code.Lines.ToString(),
                    (code as FencedCodeBlock)?.Info),
                ListBlock list => List(list),
                AlertBlock alert => Quote(alert, alert.Kind.ToString().ToLowerInvariant()),
                QuoteBlock quote => Quote(quote, null),
                Table table => new MarkdownTable(table, TableCell),
                MarkdownParser.Details details => Details(details),
                FootnoteGroup notes => notes.Count == 0 ? null : Footnotes(notes),
                HtmlBlock or LinkReferenceDefinitionGroup => null,
                ContainerBlock container => Blocks(container),
                LeafBlock { Inline: { } content } => _inline.Render(content),
                _ => null
            };
            if (child is null) continue;
            var gap = panel.Children.Count == 0 ? 0 :
                afterHeading ? 5 :
                block is HeadingBlock ? 16 : spacing;
            child.Margin = new Thickness(0, gap, 0, 0);
            panel.Children.Add(child);
            afterHeading = block is HeadingBlock;
        }

        return panel;
    }

    private Control Heading(HeadingBlock block)
    {
        var (size, lineHeight) = block.Level switch
        {
            1 => (20, 28),
            2 => (18, 26),
            3 => (16, 24),
            4 => (15, 23),
            5 => (14, 22),
            _ => (BodySize, BodyLineHeight)
        };
        var heading = _inline.Render(
            block.Inline!,
            size,
            lineHeight,
            FontWeight.SemiBold,
            muted: block.Level == 6);
        if (block.TryGetAttributes()?.Id is { Length: > 0 } id)
            view.Anchors[id] = new MarkdownView.Anchor(heading);
        return block.Level == 1
            ? new StackPanel
            {
                Spacing = 7,
                Children =
                {
                    heading,
                    Rule()
                }
            }
            : heading;
    }

    private Control List(ListBlock list)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
            RowSpacing = list.IsLoose ? 10 : 4
        };
        var indent = 0;
        for (var parent = list.Parent; parent is not null; parent = parent.Parent)
            if (parent is ListItemBlock ancestor)
                indent += ancestor.ColumnWidth;

        _ = int.TryParse(list.OrderedStart, out var start);
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var index = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var first = (item.FirstOrDefault() as ParagraphBlock)?.Inline?.FirstChild;
            Control marker;
            if (first is TaskList task)
            {
                marker = TaskMarker(task.Checked);
            }
            else if (!list.IsOrdered)
            {
                marker = Icon("lucide/dot", "ColorBrushGray2", BodyLineHeight);
                marker.Margin = new Thickness(-3, 0, -3, 0);
            }
            else
            {
                var text = new TextBlock
                {
                    Text = $"{start + index}.",
                    FontSize = BodySize,
                    LineHeight = BodyLineHeight,
                    MinWidth = 15,
                    TextAlignment = TextAlignment.Right
                };
                BindResource(text, TextBlock.ForegroundProperty, "ColorBrushGray2");
                marker = text;
            }

            marker.VerticalAlignment = VerticalAlignment.Top;
            var body = Blocks(item, list.IsLoose ? 8 : 4);
            if (body.Children.FirstOrDefault() is MarkdownText paragraph)
            {
                var prefix = first is TaskList check
                    ? check.Checked ? "[x]" : "[ ]"
                    : list.IsOrdered
                        ? $"{start + index}."
                        : "-";
                paragraph.ListMarker = prefix.PadLeft(prefix.Length + indent);
            }

            Grid.SetRow(marker, index);
            Grid.SetRow(body, index);
            Grid.SetColumn(body, 1);
            grid.Children.Add(marker);
            grid.Children.Add(body);
        }

        return grid;
    }

    private static Control TaskMarker(bool done)
    {
        var marker = done
            ? Icon("lucide/square-check")
            : Icon("lucide/square", "ColorBrushGray4");
        marker.Margin = new Thickness(-1, (BodyLineHeight - marker.Height) / 2, -1, 0);
        BindResource(
            marker,
            AutomationProperties.NameProperty,
            done ? "Markdown.Task.Done" : "Markdown.Task.Open");
        return marker;
    }

    private Control Quote(QuoteBlock quote, string? kind)
    {
        var body = Blocks(quote, 8);
        return kind switch
        {
            "note" => new MarkdownAlert(
                "Markdown.Alert.Note",
                "ColorBrush2",
                "lucide/info",
                body),
            "tip" => new MarkdownAlert(
                "Markdown.Alert.Tip",
                "ColorBrushTextGreen",
                "lucide/lightbulb",
                body),
            "important" => new MarkdownAlert(
                "Markdown.Alert.Important",
                "ColorBrushTextPurple",
                "lucide/message-square-warning",
                body),
            "warning" => new MarkdownAlert(
                "Markdown.Alert.Warning",
                "ColorBrushTextAmber",
                "lucide/triangle-alert",
                body),
            "caution" => new MarkdownAlert(
                "Markdown.Alert.Caution",
                "ColorBrushTextRed",
                "lucide/octagon-alert",
                body),
            _ => QuoteBorder(body)
        };
    }

    private static Border QuoteBorder(Control body)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 2),
            Child = body
        };
        BindResource(border, Border.BorderBrushProperty, "ColorBrushGray5");
        return border;
    }

    private Control TableCell(TableCell cell, bool header, TextAlignment alignment)
    {
        var panel = new StackPanel
        {
            Spacing = 3
        };
        foreach (var paragraph in cell.OfType<ParagraphBlock>())
            panel.Children.Add(
                _inline.Render(
                    paragraph.Inline!,
                    weight: header ? FontWeight.SemiBold : FontWeight.Normal,
                    alignment: alignment));
        return panel;
    }

    private Control Details(MarkdownParser.Details details)
    {
        if (details.FirstOrDefault() is not ParagraphBlock
            {
                Inline: { FirstChild: HtmlInline tag } content
            }
            || !MarkdownParser.IsOpeningTag(tag.Tag, "summary"))
            return new MarkdownDisclosure("", Blocks(details), details.Open);

        var inline = content.ToArray();
        var end = Array.FindIndex(
            inline,
            node => node is HtmlInline html
                && html.Tag.Equals("</summary>", StringComparison.OrdinalIgnoreCase));
        if (end < 0)
            return new MarkdownDisclosure("", Blocks(details), details.Open);

        var summary = MarkdownInlineRenderer.PlainText(inline[1..end]).Trim();
        var body = Blocks(details.Skip(1));
        var remainder = inline.Skip(end + 1).SkipWhile(n => n is LineBreakInline).ToArray();
        if (remainder.Length > 0)
        {
            if (body.Children.Count > 0)
                body.Children[0].Margin = new Thickness(0, 10, 0, 0);
            body.Children.Insert(0, _inline.Render(remainder));
        }

        return new MarkdownDisclosure(summary, body, details.Open);
    }

    private Control Footnotes(FootnoteGroup notes)
    {
        var title = Label("");
        BindResource(title, TextBlock.TextProperty, "Markdown.Footnotes");
        var result = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Rule(),
                title
            }
        };
        foreach (var note in notes.OfType<Footnote>())
        {
            var number = Label($"{note.Order}.");
            var row = new DockPanel
            {
                Children =
                {
                    number,
                    Blocks(note, 6)
                }
            };
            number.Margin = new Thickness(0, 0, 8, 0);
            view.Anchors[$"fn:{note.Order}"] = new MarkdownView.Anchor(row);
            result.Children.Add(row);
        }

        return result;
    }
}
