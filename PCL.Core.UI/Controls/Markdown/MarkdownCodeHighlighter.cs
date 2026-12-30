using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using CodePunk.Highlight.Core.SyntaxHighlighting.Abstractions;
using CodePunk.Highlight.Core.SyntaxHighlighting.Languages;
using CodePunk.Highlight.Core.SyntaxHighlighting.Tokenization;

namespace PCL.Core.UI.Controls.Markdown;

internal static partial class MarkdownCodeHighlighter
{
    private const int MaxCodeLength = 64 * 1024;
    private const int MaxTokens = 512;
    private const string Strings = """(?<text>"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])*')""";

    private const string Literals = Strings
        + @"|(?<number>\b(?:0[xX][\da-fA-F]+|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)\b)"
        + @"|\b(?:true|false|null|undefined|True|False|None)\b";

    [GeneratedRegex(
        """(?<comment>#[^\r\n]*|//[^\r\n]*)|"(?:\\.|[^"\\\r\n])*"(?=\s*:)|(?<![\w.-])[\w.-]+(?=[ \t]*[:=])|"""
        + Literals,
        RegexOptions.CultureInvariant,
        100)]
    private static partial Regex Config();

    [GeneratedRegex(
        @"(?<comment><!--[\s\S]*?(?:-->|\z))|</?[\w:.-]+|(?<![\w:.-])(?<type>[\w:.-]+)(?=\s*=)|"
        + Strings,
        RegexOptions.CultureInvariant,
        100)]
    private static partial Regex Markup();

    [GeneratedRegex(
        @"\b(?<comment>TRACE|DEBUG)\b|\b(?<error>ERROR|FATAL)\b|\b(?<number>WARN|WARNING)\b|\bINFO\b|\b\d\d:\d\d:\d\d\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        100)]
    private static partial Regex Log();

    [GeneratedRegex(
        @"^(?:(?<error>-[^\r\n]*)|(?<text>\+[^\r\n]*)|@@[^\r\n]*)",
        RegexOptions.Multiline,
        100)]
    private static partial Regex Diff();

    public static void Apply(SelectableTextBlock target, string code, string? language)
    {
        if (string.IsNullOrWhiteSpace(language) || code.Length > MaxCodeLength)
        {
            target.Text = code;
            return;
        }

        List<Highlight> highlights;
        try
        {
            highlights = HighlightCode(code, language.Trim().ToLowerInvariant());
        }
        catch (Exception ex) when (
            ex is RegexMatchTimeoutException
                or ArgumentOutOfRangeException
                or IndexOutOfRangeException)
        {
            target.Text = code;
            return;
        }

        if (highlights.Count == 0)
        {
            target.Text = code;
            return;
        }

        var inlines = new InlineCollection();
        var offset = 0;
        foreach (var (start, length, brush) in highlights)
        {
            if (start > offset)
                inlines.Add(code[offset..start]);
            var run = new Run(code.Substring(start, length));
            MarkdownStyles.BindResource(run, TextElement.ForegroundProperty, brush);
            inlines.Add(run);
            offset = start + length;
        }

        if (offset < code.Length)
            inlines.Add(code[offset..]);
        target.Inlines = inlines;
    }

    private static List<Highlight> HighlightCode(string code, string language)
    {
        var syntax = language switch
        {
            "jsonc" or "toml" or "ini" => Config(),
            "xml" or "xaml" or "axaml" => Markup(),
            "log" or "logs" => Log(),
            "diff" or "patch" => Diff(),
            _ => null
        };
        var highlights = new List<Highlight>();
        if (syntax is not null)
        {
            foreach (Match match in syntax.Matches(code))
            {
                if (highlights.Count == MaxTokens) return [];
                var brush = match.Groups switch
                {
                    var g when g["comment"].Success => "ColorBrushGray2",
                    var g when g["text"].Success => "ColorBrushTextGreen",
                    var g when g["number"].Success => "ColorBrushTextAmber",
                    var g when g["error"].Success => "ColorBrushTextRed",
                    var g when g["type"].Success => "ColorBrushTextPurple",
                    _ => "ColorBrush2"
                };
                highlights.Add(new Highlight(match.Index, match.Length, brush));
            }

            return highlights;
        }

        if (Definition(language) is not { } definition) return [];
        var offset = 0;
        foreach (var (tokenType, value) in definition.Tokenize(code))
        {
            if (value.Length == 0) continue;
            if (!code.AsSpan(offset).StartsWith(value, StringComparison.Ordinal)) return [];
            var next = offset + value.Length;
            var brush = tokenType switch
            {
                TokenType.Comment
                    => "ColorBrushGray2",
                TokenType.Type
                    => "ColorBrushTextPurple",
                TokenType.Keyword
                    => "ColorBrush2",
                TokenType.Preprocessor
                    => "ColorBrushTextRed",
                TokenType.Number
                    => "ColorBrushTextAmber",
                TokenType.String or TokenType.Identifier
                    when language is "yaml"
                        or "yml"
                        or "json"
                    && code.AsSpan(next).TrimStart().StartsWith(':')
                    => "ColorBrush2",
                TokenType.String
                    => "ColorBrushTextGreen",
                TokenType.Identifier
                    when definition is JavaLanguageDefinition
                    && value.StartsWith('@')
                    => "ColorBrushTextPurple",
                TokenType.Identifier
                    when definition is RubyLanguageDefinition
                    => "ColorBrush2",
                TokenType.Identifier
                    when language is "cpp"
                        or "c++"
                        or "hpp"
                    && value is "class"
                        or "namespace"
                        or "using"
                        or "new"
                        or "delete"
                        or "private"
                        or "public"
                        or "protected"
                        or "virtual"
                        or "override"
                        or "final"
                        or "this"
                        or "template"
                        or "typename"
                        or "constexpr"
                        or "nullptr"
                        or "try"
                        or "throw"
                        or "catch"
                    => "ColorBrush2",
                _
                    => null
            };
            if (brush is not null)
            {
                if (highlights.Count == MaxTokens)
                    return [];
                highlights.Add(new Highlight(offset, value.Length, brush));
            }

            offset = next;
        }

        return highlights;
    }

    private static ILanguageDefinition? Definition(string language)
    {
        return language switch
        {
            "bash" or "sh" or "shell" or "zsh"
                => new BashLanguageDefinition(),
            "c" or "h" or "cpp" or "c++" or "hpp"
                => new CLanguageDefinition(),
            "clojure" or "clj" or "cljs" or "cljc" or "edn"
                => new ClojureLanguageDefinition(),
            "csharp" or "cs" or "c#" or "csx" or "dotnet"
                => new CSharpLanguageDefinition(),
            "css"
                => new CssLanguageDefinition(),
            "dockerfile" or "docker"
                => new DockerfileLanguageDefinition(),
            "elixir" or "ex" or "exs"
                => new ElixirLanguageDefinition(),
            "erlang" or "erl" or "hrl"
                => new ErlangLanguageDefinition(),
            "fsharp" or "f#" or "fs" or "fsx" or "fsi"
                => new FSharpLanguageDefinition(),
            "go" or "golang"
                => new GoLanguageDefinition(),
            "graphql" or "gql"
                => new GraphQLLanguageDefinition(),
            "haskell" or "hs"
                => new HaskellLanguageDefinition(),
            "html" or "htm" or "xhtml"
                => new HtmlLanguageDefinition(),
            "http"
                => new HttpLanguageDefinition(),
            "java" or "jdk" or "jsp"
                => new JavaLanguageDefinition(),
            "javascript" or "js" or "jsx" or "mjs" or "cjs" or "node"
                => new JavaScriptLanguageDefinition(),
            "json"
                => new JsonLanguageDefinition(),
            "kotlin" or "kt" or "kts"
                => new KotlinLanguageDefinition(),
            "objectivec" or "objective-c" or "objc" or "m" or "mm"
                => new ObjectiveCLanguageDefinition(),
            "perl" or "pl" or "pm"
                => new PerlLanguageDefinition(),
            "php"
                => new PhpLanguageDefinition(),
            "powershell" or "ps1" or "psm1" or "psd1" or "pwsh"
                => new PowerShellLanguageDefinition(),
            "python" or "py" or "python3" or "pyw"
                => new PythonLanguageDefinition(),
            "r"
                => new RLanguageDefinition(),
            "ruby" or "rb"
                => new RubyLanguageDefinition(),
            "rust" or "rs"
                => new RustLanguageDefinition(),
            "scss"
                => new ScssLanguageDefinition(),
            "sql" or "tsql" or "postgres" or "postgresql" or "mysql" or "sqlite"
                => new SqlLanguageDefinition(),
            "swift"
                => new SwiftLanguageDefinition(),
            "typescript" or "ts" or "tsx" or "cts" or "mts"
                => new TypeScriptLanguageDefinition(),
            "yaml" or "yml"
                => new YamlLanguageDefinition(),
            _
                => null
        };
    }

    private readonly record struct Highlight(
        int Start,
        int Length,
        string Brush);
}