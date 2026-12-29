using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Markdig.Extensions.Tables;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed partial class MarkdownTable : Border
{
    private readonly double[] _widths;
    private double _minimumWidth;

    public MarkdownTable(Table table, Func<TableCell, bool, TextAlignment, Control> renderCell)
    {
        InitializeComponent();

        var columns = table.ColumnDefinitions;
        _widths = new double[columns.Count];
        foreach (var block in table)
        {
            var row = (TableRow)block;
            var index = Cells.RowDefinitions.Count;
            Cells.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < Math.Min(row.Count, columns.Count); column++)
            {
                var alignment = columns[column].Alignment switch
                {
                    TableColumnAlign.Center => TextAlignment.Center,
                    TableColumnAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                };
                var content = renderCell((TableCell)row[column], row.IsHeader, alignment);
                content.VerticalAlignment = VerticalAlignment.Center;
                var cell = new Border
                {
                    Padding = new Thickness(10, 5),
                    BorderThickness = new Thickness(0, index == 0 ? 0 : 1, 0, 0),
                    Child = content
                };
                MarkdownStyles.BindResource(cell, BorderBrushProperty, "ColorBrushGray6");
                if (row.IsHeader)
                    MarkdownStyles.BindResource(cell, BackgroundProperty, "ColorBrushBg1");
                Grid.SetColumn(cell, column);
                Grid.SetRow(cell, index);
                Cells.Children.Add(cell);
            }
        }
    }

    public string GetSelectedText(bool fromStart, bool throughEnd)
    {
        var columns = _widths.Length;
        var values = new string?[Cells.RowDefinitions.Count * columns];
        var start = fromStart ? 0 : values.Length;
        var end = throughEnd ? values.Length - 1 : -1;
        foreach (var cell in Cells.Children)
        {
            var index = Grid.GetRow(cell) * columns + Grid.GetColumn(cell);
            foreach (var block in cell.GetLogicalDescendants().OfType<SelectableTextBlock>())
            {
                if (block.SelectionStart == block.SelectionEnd) continue;
                var text = block.SelectedText.Replace("\uFFFC", "");
                values[index] = values[index] is { } previous ? previous + " " + text : text;
                start = Math.Min(start, index);
                end = Math.Max(end, index);
            }
        }

        var result = new StringBuilder();
        for (var i = start; i <= end; i++)
        {
            if (i > start) result.Append(i % columns == 0 ? Environment.NewLine : "\t");
            result.Append(values[i]);
        }

        return result.ToString();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Cells.ColumnDefinitions.Count == 0)
        {
            var probe = new Size(360, double.PositiveInfinity);
            foreach (var cell in Cells.Children.Take(_widths.Length * 32))
            {
                cell.Measure(probe);
                var column = Grid.GetColumn(cell);
                _widths[column] = Math.Max(_widths[column], cell.DesiredSize.Width);
            }

            foreach (var width in _widths)
            {
                var minimum = Math.Clamp(Math.Ceiling(width), 68, 132);
                _minimumWidth += minimum;
                Cells.ColumnDefinitions.Add(
                    new ColumnDefinition(Math.Max(width, minimum), GridUnitType.Star)
                    {
                        MinWidth = minimum
                    });
            }
        }

        var border = UseLayoutRounding
            ? LayoutHelper.RoundLayoutThickness(BorderThickness, LayoutHelper.GetLayoutScale(this))
            : BorderThickness;
        Cells.Width = double.IsFinite(availableSize.Width)
            ? Math.Max(_minimumWidth, availableSize.Deflate(border).Width)
            : Math.Max(_minimumWidth, _widths.Sum());
        return base.MeasureOverride(availableSize);
    }
}