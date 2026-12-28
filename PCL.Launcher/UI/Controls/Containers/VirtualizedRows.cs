using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace PCL.UI.Controls;

internal static class VirtualizedRows
{
    public static void Configure<T>(ItemsControl list, Func<T, Control> create) where T : class
    {
        if (!list.IsSet(Visual.ClipToBoundsProperty)) list.ClipToBounds = false;
        list.ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel());
        list.ItemTemplate =
            new FuncDataTemplate<T>((entry, _) => entry is null ? null : create(entry));
    }

    public static ItemsControl Create<T>(IEnumerable<T> entries, Func<T, Control> create)
        where T : class
    {
        var list = new ItemsControl();
        Configure(list, create);
        list.ItemsSource = entries;
        return list;
    }
}