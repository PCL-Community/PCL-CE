using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace PCL.Core.UI.Controls.Markdown;

public sealed record MarkdownIcon(string Name, string BrushKey);

internal static class MarkdownStyles
{
    public const double BodySize = 13;
    public const double BodyLineHeight = 21;

    public static void BindResource(AvaloniaObject target, AvaloniaProperty property, string key)
    {
        _ = target.Bind(property, new DynamicResourceExtension(key));
    }

    public static Control Icon(string name, string brushKey = "ColorBrush2", double size = 16)
    {
        return new ContentControl
        {
            Content = new MarkdownIcon(name, brushKey),
            Width = size,
            Height = size,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    public static Border Rule()
    {
        var rule = new Border
        {
            Height = 1
        };
        BindResource(rule, Border.BackgroundProperty, "ColorBrushGray5");
        return rule;
    }
}