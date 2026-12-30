using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;

namespace PCL.Core.UI.Controls;

public static class ScrollConverters
{
    public static readonly IValueConverter CanScroll =
        new FuncValueConverter<object, object>(value => value is ScrollBarVisibility visibility
            && visibility != ScrollBarVisibility.Disabled);

    public static readonly IValueConverter Horizontal =
        new FuncValueConverter<object, object>(value => value switch
        {
            Vector offset => offset.X,
            Size size => size.Width,
            _ => AvaloniaProperty.UnsetValue
        });

    public static readonly IValueConverter Vertical =
        new FuncValueConverter<object, object>(value => value switch
        {
            Vector offset => offset.Y,
            Size size => size.Height,
            _ => AvaloniaProperty.UnsetValue
        });
}