using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.AutoLinks;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace PCL.Core.UI.Controls.Markdown;

internal static partial class MarkdownParser
{
    private static readonly MarkdownPipeline Document = CreatePipeline(false);
    private static readonly MarkdownPipeline Issue = CreatePipeline(true);

    public static MarkdownDocument Parse(string source, bool issue)
    {
        return Parse(source, issue, out _);
    }

    public static MarkdownDocument Parse(string source, bool issue, out string normalized)
    {
        var pipeline = issue ? Issue : Document;
        normalized = source;
        DetailsContext? context = null;
        if (source.Contains("<details", StringComparison.OrdinalIgnoreCase))
        {
            context = new DetailsContext();
            normalized = context.Normalize(source);
        }

        return Markdig.Markdown.Parse(normalized, pipeline, context);
    }

    private static MarkdownPipeline CreatePipeline(bool issue, bool preciseSourceLocation = false)
    {
        var builder = new MarkdownPipelineBuilder
        {
            MaximumNestingDepth = 48,
            PreciseSourceLocation = preciseSourceLocation
        };
        builder.BlockParsers.Replace<QuoteBlockParser>(new QuoteParser());
        builder.BlockParsers.TryRemove<HtmlBlockParser>();
        builder.BlockParsers.Insert(0, new HtmlParser());
        builder.BlockParsers.Insert(0, new DetailsFootnoteParser());
        builder.InlineParsers.Find<EmphasisInlineParser>()!.EmphasisDescriptors.Add(
            new EmphasisDescriptor('~', 1, 2, true));
        builder.InlineParsers.InsertBefore<LinkInlineParser>(
            new AlertParser
            {
                AllowNestedAlerts = true
            });
        builder
            .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
            .UseAutoLinks(
                new AutoLinkOptions
                {
                    UseHttpsForWWWLinks = true
                })
            .UseTaskLists()
            .UsePipeTables(
                new PipeTableOptions
                {
                    UseGfmRules = true
                })
            .UseFootnotes();
        if (issue) builder.UseSoftlineBreakAsHardlineBreak();
        return builder.Build();
    }

    public static Uri? WebAddress(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && uri.Host.Length > 0
                ? uri
                : null;
    }

    [GeneratedRegex(
        """(?<name>[\w:-]+)(?:\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'=<>]+)))?""",
        RegexOptions.NonBacktracking)]
    private static partial Regex AttributePattern();

    public static Dictionary<string, string> Attributes(string tag)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in AttributePattern().Matches(tag))
            attributes.TryAdd(
                match.Groups["name"].Value,
                WebUtility.HtmlDecode(match.Groups["value"].Value));
        return attributes;
    }

    [GeneratedRegex(
        @"(?<![\w./@#-])(?:(?<repo>[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100})?#(?<number>[1-9]\d{0,9})|@(?<user>[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?))(?![\w/-])",
        RegexOptions.CultureInvariant)]
    public static partial Regex ReferencePattern();

    public static string? ReferenceUrl(Match match, string? repository)
    {
        if (match.Groups["user"].Success)
            return $"https://github.com/{match.Groups["user"].Value}";
        var repo = match.Groups["repo"].Success ? match.Groups["repo"].Value : repository;
        return string.IsNullOrEmpty(repo)
            ? null
            : $"https://github.com/{repo}/issues/{match.Groups["number"].Value}";
    }

    internal static bool IsOpeningTag(ReadOnlySpan<char> text, ReadOnlySpan<char> name)
    {
        return text.Length >= name.Length + 2
            && text[0] == '<'
            && text[1..].StartsWith(name, StringComparison.OrdinalIgnoreCase)
            && (text[name.Length + 1] == '>' || char.IsWhiteSpace(text[name.Length + 1]));
    }

    internal static bool IsClosingTag(ReadOnlySpan<char> tag, ReadOnlySpan<char> name)
    {
        return tag.StartsWith("</")
            && tag[^1] == '>'
            && tag[2..^1].TrimEnd().Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAlert(ReadOnlySpan<char> text)
    {
        return text.StartsWith("[!NOTE]", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("[!TIP]", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("[!IMPORTANT]", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("[!WARNING]", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("[!CAUTION]", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class AlertParser : AlertInlineParser
    {
        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            return IsAlert(slice.AsSpan()) && base.Match(processor, ref slice);
        }
    }

    private sealed class QuoteParser : QuoteBlockParser
    {
        public override BlockState TryOpen(BlockProcessor processor)
        {
            var state = base.TryOpen(processor);
            var line = processor.Line.AsSpan().TrimStart();
            if (state == BlockState.Continue
                && line.EndsWith("\\")
                && line.IndexOf(']') == line.Length - 2
                && IsAlert(line))
                processor.Line.End--;
            return state;
        }
    }

    internal sealed class Details(BlockParser parser, bool open) : ContainerBlock(parser)
    {
        public bool Open { get; } = open;

        public static Details? FindInnermost(Block? block)
        {
            while (block != null && block is not Details)
                block = block.Parent;
            return block as Details;
        }
    }

    private sealed class DetailsFootnoteParser : FootnoteParser
    {
        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            var state = base.TryContinue(processor, block);
            return state == BlockState.ContinueDiscard
                && Details.FindInnermost(processor.CurrentBlock) != null
                    ? BlockState.Continue
                    : state;
        }
    }

    private sealed class DetailsContext : MarkdownParserContext
    {
        private static readonly MarkdownPipeline Scanner =
            CreatePipeline(false, true);

        public Dictionary<int, string> Tags { get; } = [];

        public string Normalize(string source)
        {
            var document = Markdig.Markdown.Parse(source, Scanner);
            if (document.LineStartIndexes is not { } lines) return source;
            var tags = document
                .Descendants<HtmlInline>()
                .Where(t => IsOpeningTag(t.Tag, "details") || IsClosingTag(t.Tag, "details"))
                .OrderBy(t => t.Span.Start);
            var result = new StringBuilder(source.Length);
            var offset = 0;
            var depth = 0;
            foreach (var tag in tags)
            {
                var start = tag.Span.Start;
                var closing = tag.Tag[1] == '/';
                var line = source.AsSpan(lines[tag.Line]..start);
                var prefix = line[..^line.TrimStart(" \t>").Length];
                if (closing && depth == 0) continue;
                if (tag.Parent?.ParentBlock?.Parent is TableCell
                    && (!closing || line.Length > prefix.Length))
                    continue;
                depth += closing ? -1 : 1;
                var contentStart = lines[tag.Line] + prefix.Length;
                var indent = 0;
                if (tag.Parent?.ParentBlock is ParagraphBlock
                    {
                        Parent: ListItemBlock item
                    } paragraph
                    && paragraph.Line == tag.Line)
                {
                    indent = Math.Max(0, paragraph.Span.Start - contentStart);
                    contentStart += indent;
                    var list = item.Parent;
                    while (list?.Parent is ListItemBlock parent) list = parent.Parent;
                    if (list?.Parent is Footnote note && note.Line == tag.Line)
                    {
                        if (offset <= note.Span.Start)
                        {
                            result.Append(source, offset, note.Span.Start - offset);
                            result.Append('\n').Append(prefix).Append("    ");
                            offset = list.Span.Start;
                        }

                        indent = 4 + paragraph.Span.Start - list.Span.Start;
                    }
                }

                result.Append(source, offset, start - offset);
                if (start > contentStart
                    && tag is not { PreviousSibling: null, Parent.ParentBlock.Parent: Footnote })
                    result.Append('\n').Append(prefix).Append(' ', indent);
                Tags.Add(result.Length, tag.Tag);
                result.Append(tag.Tag);
                offset = tag.Span.End + 1;
                if (!closing) continue;

                while (offset < source.Length && source[offset] is ' ' or '\t') offset++;
                if (offset < source.Length && source[offset] is not ('\r' or '\n'))
                    result.Append('\n').Append(prefix).Append(' ', indent);
            }

            return result.Append(source, offset, source.Length - offset).ToString();
        }
    }

    private sealed class HtmlParser : HtmlBlockParser
    {
        public override BlockState TryOpen(BlockProcessor processor)
        {
            if (processor.IsCodeIndent) return BlockState.None;
            var line = processor.Line.AsSpan();
            if (line.StartsWith("<!--"))
            {
                var close = line.IndexOf("-->");
                return close >= 0 && !line[(close + 3)..].Trim().IsEmpty
                    ? BlockState.None
                    : base.TryOpen(processor);
            }

            if (processor.Context is not DetailsContext context
                || !context.Tags.TryGetValue(processor.Start, out var tag)
                || !IsOpeningTag(tag, "details")) return BlockState.None;

            var attributes = Attributes(tag);
            var details = new Details(this, attributes.ContainsKey("open"))
            {
                Column = processor.Column,
                Span = new SourceSpan(processor.Start, processor.Line.End)
            };
            processor.NewBlocks.Push(details);
            for (var i = 0; i < tag.Length; i++) processor.NextChar();
            return BlockState.Continue;
        }

        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (block is not Details details)
                return base.TryContinue(processor, block);

            details.UpdateSpanEnd(processor.Line.End);
            if (processor.Context is DetailsContext context
                && context.Tags.TryGetValue(processor.Start, out var tag)
                && IsClosingTag(tag, "details")
                && Details.FindInnermost(processor.CurrentBlock) == details)
                return BlockState.BreakDiscard;

            processor.GoToColumn(processor.ColumnBeforeIndent);
            return BlockState.Continue;
        }
    }
}