using Avalonia;
using Avalonia.Controls;

namespace PCL.UI.Controls;

internal sealed class TagPanel : StackPanel
{
    public TagPanel()
    {
        ClipToBounds = true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        var limit = availableSize.Width - Math.Min(96d, availableSize.Width / 3d);
        if (size.Width <= limit)
            return size;

        var width = 0d;
        foreach (
            var next in Children
                .Select(tag => width + tag.DesiredSize.Width)
                .TakeWhile(next => !(next > limit)))
            width = next;

        return new Size(width, size.Height);
    }
}