using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Markdig.Syntax;
using PCL.Core.Logging;
using PCL.Core.Platform;

namespace PCL.Core.UI.Controls.Markdown;

public sealed partial class MarkdownView : ContentControl
{
    public MarkdownView()
    {
        InitializeComponent();
        EnableSelection();
    }

    public MarkdownView(
        string content,
        bool isGitHubIssue = false,
        string? repository = null) : this()
    {
        try
        {
            if (content.Length <= 512_000)
            {
                var document = MarkdownParser.Parse(content, isGitHubIssue);
                if (!document.Descendants().Skip(12_000).Any())
                {
                    Content = new MarkdownBlockRenderer(this, repository).Render(document);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Markdown", "Markdown rendering failed");
        }

        var fallback = new SelectableTextBlock
        {
            Text = content,
            FontSize = MarkdownStyles.BodySize,
            LineHeight = MarkdownStyles.BodyLineHeight,
            TextWrapping = TextWrapping.Wrap
        };
        MarkdownStyles.BindResource(fallback, TextBlock.ForegroundProperty, "ColorBrush1");
        Content = fallback;
    }

    internal Dictionary<string, Anchor> Anchors { get; } = new(StringComparer.Ordinal);

    internal void Navigate(string destination)
    {
        if (destination.StartsWith('#'))
        {
            if (!Anchors.TryGetValue(
                    Uri.UnescapeDataString(destination[1..]),
                    out var anchor))
                return;

            var (target, offset) = anchor;
            foreach (var disclosure in target.GetVisualAncestors().OfType<MarkdownDisclosure>())
                disclosure.Expanded = true;
            UpdateLayout();
            if (target.Focusable) target.Focus();
            var origin = offset > 0 && target is MarkdownText text
                ? text.TextLayout.HitTestTextPosition(offset).TopLeft
                : default;
            var scroll = this.FindAncestorOfType<ScrollViewer>();
            if (scroll?.Content is Visual document
                && target.TranslatePoint(origin, document) is { } point)
                scroll.Offset = new Vector(0, Math.Max(0, point.Y - 6));
            else
                target.BringIntoView();
            return;
        }

        if (MarkdownInlineRenderer.ExternalAddress(destination) is not { } uri) return;
        try
        {
            ApplicationRuntime.GetRequiredService<IShellLauncher>().OpenUrl(uri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Markdown", "Could not open link");
        }
    }

    internal readonly record struct Anchor(Control Target, int Offset = 0);
}