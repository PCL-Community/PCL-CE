using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed class MarkdownHorizontalScrollViewer : ScrollViewer
{
    public MarkdownHorizontalScrollViewer()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None
            || e.Key is not (Key.Left or Key.Right)
            || Extent.Width <= Viewport.Width) return;

        var right = FlowDirection == FlowDirection.LeftToRight ? Key.Right : Key.Left;
        if (e.Key == right)
            LineRight();
        else
            LineLeft();
        e.Handled = true;
    }
}