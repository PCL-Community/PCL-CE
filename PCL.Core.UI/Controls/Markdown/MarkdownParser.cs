using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.AutoLinks;
using Markdig.Extensions.Tables;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Syntax;

namespace PCL.Core.UI.Controls.Markdown;

internal static partial class MarkdownParser
{
    private static readonly MarkdownPipeline Document = CreatePipeline(false);
    private static readonly MarkdownPipeline Issue = CreatePipeline(true);

    public static MarkdownDocument Parse(string source, bool issue)
    {
        return Markdig.Markdown.Parse(source, issue ? Issue : Document);
    }

    private static MarkdownPipeline CreatePipeline(bool issue)
    {
        var builder = new MarkdownPipelineBuilder
        {
            MaximumNestingDepth = 48
        };
        builder.BlockParsers.Replace<QuoteBlockParser>(new QuoteParser());
        builder.BlockParsers.TryRemove<HtmlBlockParser>();
        builder.BlockParsers.Insert(0, new HtmlParser());
        builder.InlineParsers.Find<EmphasisInlineParser>()!.EmphasisDescriptors.Add(
            new EmphasisDescriptor('~', 1, 2, true));
        builder
            .UseAlertBlocks(allowNestedAlerts: true)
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

    private sealed class QuoteParser : QuoteBlockParser
    {
        public override BlockState TryOpen(BlockProcessor processor)
        {
            var state = base.TryOpen(processor);
            var line = processor.Line.AsSpan().TrimStart();
            if (state == BlockState.Continue
                && line is "[!NOTE]\\"
                    or "[!TIP]\\"
                    or "[!IMPORTANT]\\"
                    or "[!WARNING]\\"
                    or "[!CAUTION]\\")
                processor.Line.End--;
            return state;
        }
    }

    internal sealed class Details(BlockParser parser, bool open) : ContainerBlock(parser)
    {
        public bool Open { get; } = open;
        public bool Closed { get; set; }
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

            if (!IsOpeningTag(line, "details")) return BlockState.None;

            var end = line.IndexOf('>');
            if (end < 0) return BlockState.None;
            var attributes = Attributes(line[..(end + 1)].ToString());
            var details = new Details(this, attributes.ContainsKey("open"))
            {
                Column = processor.Column,
                Span = new SourceSpan(processor.Start, processor.Line.End)
            };
            processor.NewBlocks.Push(details);
            if (line.TrimEnd().EndsWith("</details>", StringComparison.OrdinalIgnoreCase))
            {
                details.Closed = true;
                processor.Line.End = processor.Line.Start
                    + line.TrimEnd().Length
                    - "</details>".Length
                    - 1;
            }

            for (var i = 0; i <= end; i++) processor.NextChar();
            return BlockState.Continue;
        }

        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (block is not Details details)
                return base.TryContinue(processor, block);

            if (details.Closed)
            {
                if (processor.CurrentBlock is ParagraphBlock paragraph) processor.Close(paragraph);
                return BlockState.Break;
            }

            details.UpdateSpanEnd(processor.Line.End);
            var line = processor.Line.AsSpan().TrimEnd();
            if (line.EndsWith("</details>", StringComparison.OrdinalIgnoreCase))
            {
                var child = processor.CurrentBlock;
                while (child != null
                       && child != details
                       && child is not (Details { Closed: false } or FencedCodeBlock or HtmlBlock))
                    child = child.Parent;
                if (child == details)
                {
                    if (line.TrimStart().Length == "</details>".Length)
                        return BlockState.BreakDiscard;
                    details.Closed = true;
                }
            }

            processor.GoToColumn(processor.ColumnBeforeIndent);
            return BlockState.Continue;
        }
    }
}