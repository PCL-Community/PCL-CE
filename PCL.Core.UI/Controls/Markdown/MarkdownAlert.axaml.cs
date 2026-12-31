using Avalonia.Controls;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed partial class MarkdownAlert : Grid
{
    public MarkdownAlert(
        string titleKey,
        string color,
        string icon,
        Control body)
    {
        InitializeComponent();
        MarkdownStyles.BindResource(Tint, Border.BackgroundProperty, color);
        MarkdownStyles.BindResource(Accent, Border.BorderBrushProperty, color);
        MarkdownStyles.BindResource(Title, TextBlock.ForegroundProperty, color);
        MarkdownStyles.BindResource(Title, TextBlock.TextProperty, titleKey);
        Symbol.Content = new MarkdownIcon(icon, color);
        Panel.Children.Add(body);
    }
}