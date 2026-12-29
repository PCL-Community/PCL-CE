using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax.Inlines;
using Inline = Markdig.Syntax.Inlines.Inline;
using static PCL.Core.UI.Controls.Markdown.MarkdownStyles;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed partial class MarkdownInlineRenderer(MarkdownView view, string? repository)
{
    private int _images;
    private TextDecorationCollection? _strikethrough;

    public Control Render(
        IEnumerable<Inline> content,
        double size = BodySize,
        double height = BodyLineHeight,
        FontWeight weight = FontWeight.Normal,
        TextAlignment alignment = TextAlignment.Left,
        bool muted = false)
    {
        var nodes = content.ToArray();
        if (!nodes.Any(IsImage)) return RenderText(nodes);

        var panel = new StackPanel
        {
            Spacing = 8
        };
        var textStart = 0;
        for (var start = 0; start < nodes.Length;)
        {
            var end = Array.FindIndex(
                nodes,
                start,
                node => node is LineBreakInline
                    || (node is HtmlInline tag && TagName(tag.Tag) == "br"));
            if (end < 0) end = nodes.Length;
            var line = nodes[start..end];
            if (line.Any(IsImage)
                && line.All(n => IsImage(n)
                    || (n is LiteralInline text && text.Content.IsEmptyOrWhitespace())))
            {
                if (start > textStart + 1)
                    panel.Children.Add(RenderText(nodes[textStart..(start - 1)]));
                foreach (var image in line.Where(IsImage))
                {
                    var control = image is LinkInline { IsImage: false } link
                        ? CreateImage(link.FirstChild!, false, link.Url)
                        : CreateImage(image, false, null);
                    panel.Children.Add(control ?? RenderText([image]));
                }

                textStart = end + 1;
            }

            start = end + 1;
        }

        if (textStart == 0) return RenderText(nodes);
        if (textStart < nodes.Length) panel.Children.Add(RenderText(nodes[textStart..]));
        return panel;

        Control RenderText(Inline[] elements)
        {
            var text = new MarkdownText(view)
            {
                IsTabStop = false,
                FontSize = size,
                FontWeight = weight,
                LineHeight = height,
                SelectionForegroundBrush = null,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = alignment
            };
            BindResource(
                text,
                TextBlock.ForegroundProperty,
                muted ? "ColorBrushGray2" : "ColorBrush1");
            BindResource(
                text,
                SelectableTextBlock.SelectionBrushProperty,
                "ColorBrushTextBoxSelection");
            Append(text, elements, new Format());
            return text;
        }
    }

    private void Append(MarkdownText block, IEnumerable<Inline> children, Format format)
    {
        foreach (var node in children)
            switch (node)
            {
                case TaskList:
                    break;

                case LiteralInline literal:
                {
                    var value = literal.Content.ToString();
                    if (literal.PreviousSibling is TaskList)
                        value = value.TrimStart();
                    if (format.Code || format.Link != null || literal.Parent is LinkInline)
                        Write(value, format);
                    else
                        References(value, literal.IsFirstCharacterEscaped);
                    break;
                }

                case HtmlEntityInline entity:
                {
                    Write(entity.Transcoded.ToString(), format);
                    break;
                }

                case LineBreakInline line:
                {
                    Write(line.IsHard ? "\n" : " ", format);
                    break;
                }

                case CodeInline code:
                {
                    Write(
                        code.Content,
                        format with
                        {
                            Code = true
                        });
                    break;
                }

                case EmphasisInline emphasis:
                {
                    var style = emphasis switch
                    {
                        { DelimiterChar: '~' }
                            => format with
                            {
                                Strike = true
                            },
                        { DelimiterCount: 2 }
                            => format with
                            {
                                Bold = true
                            },
                        _
                            => format with
                            {
                                Italic = true
                            }
                    };
                    Append(block, emphasis, style);
                    break;
                }

                case LinkInline { IsImage: true }:
                case HtmlInline html when IsImage(html):
                {
                    if (CreateImage(node, true, format.Link) is { } icon)
                    {
                        block.AddControl(icon);
                    }
                    else
                    {
                        var (source, alt, _, _) = ImageInfo(node);
                        Write(
                            string.IsNullOrWhiteSpace(alt) ? source ?? "" : alt,
                            format with
                            {
                                Link = format.Link ?? AllowedLink(source)
                            });
                    }

                    break;
                }

                case LinkInline link:
                {
                    var url = link.GetDynamicUrl?.Invoke() ?? link.Url;
                    Append(
                        block,
                        link,
                        format with
                        {
                            Link = AllowedLink(url)
                        });
                    break;
                }

                case AutolinkInline auto:
                {
                    Write(
                        auto.Url,
                        format with
                        {
                            Link = AllowedLink(auto.IsEmail ? $"mailto:{auto.Url}" : auto.Url)
                        });
                    break;
                }

                case FootnoteLink { IsBackLink: true } back:
                {
                    var button = new Button
                    {
                        Content = Icon("lucide/corner-up-left", size: 15),
                        Padding = new Thickness(4, 2),
                        BorderThickness = new Thickness(0),
                        Background = Brushes.Transparent
                    };
                    BindResource(button, AutomationProperties.NameProperty, "Common.Action.Back");
                    BindResource(button, ToolTip.TipProperty, "Common.Action.Back");
                    button.Click += (_, _) => view.Navigate($"#fnref:{back.Index}");
                    block.AddControl(button);
                    break;
                }

                case FootnoteLink note:
                {
                    var order = note.Footnote.Order;
                    view.Anchors[$"fnref:{note.Index}"] = block.CurrentAnchor;
                    Write(
                        $"[{order}]",
                        format with
                        {
                            Baseline = BaselineAlignment.Superscript,
                            Link = $"#fn:{order}"
                        });
                    break;
                }

                case HtmlInline html:
                {
                    var name = TagName(html.Tag);
                    switch (name)
                    {
                        case "br":
                        {
                            Write("\n", format);
                            break;
                        }

                        case "kbd" or "code":
                        {
                            format = format with
                            {
                                Code = true
                            };
                            break;
                        }

                        case "/kbd" or "/code":
                        {
                            format = format with
                            {
                                Code = false
                            };
                            break;
                        }

                        case "sub" or "sup" or "/sub" or "/sup":
                        {
                            format = format with
                            {
                                Baseline = name switch
                                {
                                    "sub" => BaselineAlignment.Subscript,
                                    "sup" => BaselineAlignment.Superscript,
                                    _ => null
                                }
                            };
                            break;
                        }

                        case "summary" or "/summary":
                        {
                            format = format with
                            {
                                Bold = name == "summary"
                            };
                            break;
                        }

                        case "a":
                        {
                            format = format with
                            {
                                Link = AllowedLink(
                                    MarkdownParser.Attributes(html.Tag).GetValueOrDefault("href"))
                            };
                            break;
                        }

                        case "/a":
                        {
                            format = format with
                            {
                                Link = null
                            };
                            break;
                        }
                    }

                    break;
                }

                case ContainerInline nested:
                {
                    Append(block, nested, format);
                    break;
                }

                default:
                {
                    Write(node.ToString() ?? "", format);
                    break;
                }
            }

        return;

        void References(string text, bool escaped)
        {
            var offset = 0;
            foreach (Match match in EmailPattern().Matches(text))
            {
                if ((escaped && match.Index == 0)
                    || AllowedLink($"mailto:{match.Value}") is not { } url)
                    continue;

                GitHubReferences(text[offset..match.Index], escaped && offset == 0);
                Write(
                    match.Value,
                    format with
                    {
                        Link = url
                    });
                offset = match.Index + match.Length;
            }

            GitHubReferences(text[offset..], escaped && offset == 0);
        }

        void GitHubReferences(string text, bool escaped)
        {
            var offset = 0;
            foreach (Match match in MarkdownParser.ReferencePattern().Matches(text))
            {
                if (escaped && match.Index == 0) continue;
                var url = MarkdownParser.ReferenceUrl(match, repository);
                if (url is null)
                    continue;

                Write(text[offset..match.Index], format);
                Write(
                    match.Value,
                    format with
                    {
                        Link = url
                    });
                offset = match.Index + match.Length;
            }

            Write(text[offset..], format);
        }

        void Write(string text, Format style)
        {
            if (text.Length == 0)
                return;

            var run = new Run(text);
            if (style.Code)
                BindResource(run, TextElement.FontFamilyProperty, "LaunchMonospaceFontFamily");
            if (style.Bold)
                run.FontWeight = FontWeight.Bold;
            if (style.Italic)
                run.FontStyle = FontStyle.Italic;
            if (style.Strike)
                run.TextDecorations = _strikethrough ??=
                [
                    new TextDecoration
                    {
                        Location = TextDecorationLocation.Strikethrough
                    }
                ];
            if (style.Baseline is { } baseline)
            {
                run.BaselineAlignment = baseline;
                run.FontSize = block.FontSize * 0.8;
            }

            if (style.Link != null)
                BindResource(run, TextElement.ForegroundProperty, "ColorBrush2");
            block.AddRun(run, style.Link, style.Code);
        }
    }

    private static string? AllowedLink(string? url)
    {
        return url?.StartsWith('#') == true
            || ExternalAddress(url) != null
                ? url
                : null;
    }

    [GeneratedRegex(
        @"(?<![\w.+@/-])[A-Za-z0-9_+-]+(?:\.[A-Za-z0-9_+-]+)*@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+(?![\w@-])")]
    private static partial Regex EmailPattern();

    internal static Uri? ExternalAddress(string? url)
    {
        if (url?.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) != true)
            return MarkdownParser.WebAddress(url);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        var recipient = $"{Uri.UnescapeDataString(uri.UserInfo)}@{uri.Host}";
        return uri is
            {
                UserInfo.Length: > 0,
                Host.Length: > 0,
                AbsolutePath.Length: 0,
                IsDefaultPort: true,
                Fragment.Length: 0
            }
            && MailAddress.TryCreate(recipient, out var mailbox)
            && mailbox.Address == recipient
            && (uri.Query.Length == 0
                || !uri
                    .Query[1..]
                    .Split('&')
                    .Where(field => !field.StartsWith(
                        "body=",
                        StringComparison.OrdinalIgnoreCase))
                    .Any(field =>
                        !field.StartsWith("subject=", StringComparison.OrdinalIgnoreCase)
                        || Uri.UnescapeDataString(field).Any(char.IsControl)))
                ? uri
                : null;
    }

    private static string TagName(string tag)
    {
        var name = tag.AsSpan(1, tag.Length - 2).TrimEnd('/');
        var end = name.IndexOfAny(" \t\r\n");
        return (end < 0 ? name : name[..end]).ToString().ToLowerInvariant();
    }

    private static bool IsImage(Inline node)
    {
        return node switch
        {
            LinkInline { IsImage: true }
                => true,
            LinkInline { FirstChild: not null } link
                when link.FirstChild == link.LastChild
                => IsImage(link.FirstChild),
            HtmlInline html
                => TagName(html.Tag) == "img",
            _
                => false
        };
    }

    private static (string? Source, string Alt, int? Width, int? Height) ImageInfo(Inline node)
    {
        if (node is LinkInline link)
            return (link.Url, PlainText(link), null, null);

        var attributes = MarkdownParser.Attributes(((HtmlInline)node).Tag);
        return (attributes.GetValueOrDefault("src"),
            attributes.GetValueOrDefault("alt", ""),
            Dimension("width"),
            Dimension("height"));

        int? Dimension(string key)
        {
            return int.TryParse(attributes.GetValueOrDefault(key), out var value)
                && value > 0
                    ? value
                    : null;
        }
    }

    private MarkdownImage? CreateImage(Inline node, bool inline, string? link)
    {
        var (source, alt, width, height) = ImageInfo(node);
        if (_images >= 16 || MarkdownParser.WebAddress(source) is not { } uri)
            return null;

        _images++;
        return new MarkdownImage(
            uri,
            alt,
            width,
            height,
            inline,
            AllowedLink(link) is { } url ? () => view.Navigate(url) : null);
    }

    public static string PlainText(IEnumerable<Inline> children)
    {
        var text = new StringBuilder();
        foreach (var child in children)
            text.Append(
                child switch
                {
                    LiteralInline literal => literal.Content.ToString(),
                    HtmlEntityInline entity => entity.Transcoded.ToString(),
                    CodeInline code => code.Content,
                    LineBreakInline => " ",
                    AutolinkInline auto => auto.Url,
                    ContainerInline nested => PlainText(nested),
                    _ => ""
                });
        return text.ToString();
    }

    private readonly record struct Format(
        bool Bold = false,
        bool Italic = false,
        bool Strike = false,
        bool Code = false,
        BaselineAlignment? Baseline = null,
        string? Link = null);
}