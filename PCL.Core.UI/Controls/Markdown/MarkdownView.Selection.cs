using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Core.Logging;

namespace PCL.Core.UI.Controls.Markdown;

public sealed partial class MarkdownView
{
    private Drag? _drag;
    private Point _scrollPoint;
    private IDisposable? _scrollTimer;

    internal Dictionary<SelectableTextBlock, string> ListMarkers { get; } = [];

    private IEnumerable<SelectableTextBlock> TextBlocks =>
        this
            .GetLogicalDescendants()
            .OfType<SelectableTextBlock>()
            .Where(block => block.IsEffectivelyVisible
                && !block
                    .GetLogicalAncestors()
                    .Any(parent => parent is Visual { IsVisible: false }));

    internal string SelectedText
    {
        get
        {
            var blocks = TextBlocks.ToArray();
            var first = Array.FindIndex(
                blocks,
                block => block.SelectionStart != block.SelectionEnd);
            if (first < 0) return "";
            var last = Array.FindLastIndex(
                blocks,
                block => block.SelectionStart != block.SelectionEnd);
            var all = blocks.All(block =>
                Math.Abs(block.SelectionEnd - block.SelectionStart) == TextLength(block));
            var result = new StringBuilder();
            for (var i = first; i <= last; i++)
            {
                var block = blocks[i];
                if (block.SelectionStart == block.SelectionEnd) continue;
                if (result.Length > 0) result.AppendLine();
                if ((all || first != last)
                    && Math.Min(block.SelectionStart, block.SelectionEnd) == 0
                    && ListMarkers.TryGetValue(block, out var marker))
                    result.Append(marker).Append(' ');
                if (block.FindLogicalAncestorOfType<MarkdownTable>() is { } table)
                {
                    var fromStart = all || i > first;
                    while (i < last
                           && blocks[i + 1].FindLogicalAncestorOfType<MarkdownTable>() == table)
                        i++;
                    result.Append(table.GetSelectedText(fromStart, all || i < last));
                    continue;
                }

                var text = block.SelectedText;
                result.Append(block is MarkdownText ? text.Replace("\uFFFC", "") : text);
            }

            return result.ToString();
        }
    }

    private void EnableSelection()
    {
        AddHandler(KeyDownEvent, OnSelectionKey, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, StartSelection, RoutingStrategies.Bubble, true);
        AddHandler(PointerMovedEvent, ExtendSelection, RoutingStrategies.Bubble, true);
        AddHandler(PointerReleasedEvent, (_, _) => EndDrag(), RoutingStrategies.Bubble, true);
        AddHandler(SelectableTextBlock.CopyingToClipboardEvent, CopySelection);
        Unloaded += (_, _) => EndDrag();
    }

    public void SelectAll()
    {
        EndDrag();
        if (!IsKeyboardFocusWithin && IsLoaded) Focus();
        foreach (var block in TextBlocks)
            block.SelectAll();
    }

    private void OnSelectionKey(object? sender, KeyEventArgs e)
    {
        var keys = Application.Current?.PlatformSettings?.HotkeyConfiguration;
        if (keys is null) return;
        if (keys.SelectAll.Any(key => key.Matches(e)))
        {
            SelectAll();
            e.Handled = true;
        }
        else if (keys.Copy.Any(key => key.Matches(e)))
        {
            CopySelection(this, e);
        }
    }

    private async void CopySelection(object? sender, RoutedEventArgs e)
    {
        var text = SelectedText;
        if (text.Length == 0 || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        e.Handled = true;
        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Markdown", "复制选中文本失败");
        }
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (e.Source is Control source
            && (source.ContextFlyout?.IsOpen == true || source.ContextMenu?.IsOpen == true))
            return;
        EndDrag();
        foreach (var block in TextBlocks)
            block.ClearSelection();
    }

    private void StartSelection(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        EndDrag();
        var blocks = TextBlocks.ToArray();
        var anchor = Array.IndexOf(blocks, e.Pointer.Captured as SelectableTextBlock);
        for (var i = 0; i < blocks.Length; i++)
            if (i != anchor)
                blocks[i].ClearSelection();
        if (anchor >= 0 && e.ClickCount == 1)
            _drag = new Drag(blocks, anchor, blocks[anchor].SelectionStart, e.Pointer);
    }

    private void ExtendSelection(object? sender, PointerEventArgs e)
    {
        if (_drag is not { } drag || drag.Pointer != e.Pointer) return;
        if (e.Pointer.Captured != drag.Blocks[drag.Anchor]
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }

        SelectTo(drag, e.GetPosition(this));
        if (this.FindAncestorOfType<ScrollViewer>() is not { } scroll) return;
        _scrollPoint = e.GetPosition(scroll);
        if (_scrollPoint.Y >= 0 && _scrollPoint.Y <= scroll.Bounds.Height)
        {
            _scrollTimer?.Dispose();
            _scrollTimer = null;
            return;
        }

        _scrollTimer ??= DispatcherTimer.Run(
            () =>
            {
                if (_drag != drag || drag.Pointer.Captured != drag.Blocks[drag.Anchor])
                    return false;
                var distance = _scrollPoint.Y - Math.Clamp(_scrollPoint.Y, 0, scroll.Bounds.Height);
                scroll.Offset =
                    scroll.Offset.WithY(scroll.Offset.Y + Math.Clamp(distance, -24, 24));
                if (scroll.TranslatePoint(_scrollPoint, this) is { } point)
                    SelectTo(drag, point);
                return true;
            },
            TimeSpan.FromMilliseconds(25));
    }

    private void EndDrag()
    {
        _drag = null;
        _scrollTimer?.Dispose();
        _scrollTimer = null;
    }

    private void SelectTo(Drag drag, Point point)
    {
        var blocks = drag.Blocks;
        var closest = double.PositiveInfinity;
        var target = drag.Anchor;
        var local = default(Point);
        for (var step = 0; step < blocks.Length; step++)
        {
            var i = (drag.Target + step) % blocks.Length;
            var block = blocks[i];
            if (this.TranslatePoint(point, block) is not { } p) continue;
            var dx = p.X - Math.Clamp(p.X, 0, block.Bounds.Width);
            var dy = p.Y - Math.Clamp(p.Y, 0, block.Bounds.Height);
            var distance = dx * dx + dy * dy;
            if (distance >= closest) continue;
            closest = distance;
            target = i;
            local = p;
            if (distance == 0) break;
        }

        var last = blocks[target];
        var position = local - new Point(last.Padding.Left, last.Padding.Top);
        var offset = position.Y < 0 ? 0 :
            position.Y >= last.TextLayout.Height ? TextLength(last) :
            last.TextLayout.HitTestPoint(position).TextPosition;
        var firstIndex = Math.Min(drag.Anchor, target);
        var lastIndex = Math.Max(drag.Anchor, target);
        for (var i = Math.Min(firstIndex, drag.Target); i <= Math.Max(lastIndex, drag.Target); i++)
        {
            var block = blocks[i];
            if (i < firstIndex || i > lastIndex)
            {
                block.ClearSelection();
                continue;
            }

            if (i != target
                && i != drag.Anchor
                && i != drag.Target
                && block.SelectionStart != block.SelectionEnd)
                continue;
            var length = TextLength(block);
            block.SelectionStart =
                i == drag.Anchor ? drag.Offset : target < drag.Anchor ? length : 0;
            block.SelectionEnd = i == target ? offset : target < drag.Anchor ? 0 : length;
        }

        drag.Target = target;
    }

    private static int TextLength(SelectableTextBlock block)
    {
        return block.Text?.Length ?? block.Inlines?.Text?.Length ?? 0;
    }

    private sealed record Drag(
        SelectableTextBlock[] Blocks,
        int Anchor,
        int Offset,
        IPointer Pointer)
    {
        public int Target { get; set; } = Anchor;
    }
}