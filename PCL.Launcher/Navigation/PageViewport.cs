using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using PCL.UI.Controls;

namespace PCL.Navigation;

internal sealed class PageViewport : Control
{
    private readonly HashSet<Control> _retained = [];

    public Control? Content
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            if (field is not null)
            {
                VisualChildren.Remove(field);
                if (!_retained.Contains(field))
                    LogicalChildren.Remove(field);
            }

            field = value;
            if (value is not null)
            {
                if (!_retained.Contains(value))
                    LogicalChildren.Add(value);
                VisualChildren.Add(value);
            }

            InvalidateMeasure();
        }
    }

    public void Prepare(Control page)
    {
        if (page.Parent is not null) return;
        LogicalChildren.Add(page);
        _retained.Add(page);
        PrepareInputs(page);
    }

    private static void PrepareInputs(ILogical node)
    {
        switch (node)
        {
            case Control { IsVisible: false }:
                return;
            case Control control and (MyComboBox or MyTextBox):
                control.ApplyTemplate();
                return;
        }

        var children = node.LogicalChildren;
        foreach (var t in children)
            PrepareInputs(t);
    }

    public void RetainContent()
    {
        if (Content is { } content) _retained.Add(content);
    }

    public void Release(Control page)
    {
        if (_retained.Remove(page) && !ReferenceEquals(Content, page))
            LogicalChildren.Remove(page);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Content?.Measure(availableSize);
        return Content?.DesiredSize ?? default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Content?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}