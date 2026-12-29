using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace PCL.UI.Controls;

/// <summary>
/// 懒加载占位控件：首次进入可视区域时用真实控件替换自己。 设置 <see cref="RecycleOffscreen" /> 后，真实控件离开可视区域超过一个视口时
/// 会被移除并重新换回占位控件，避免长列表持续持有全部真实控件。
/// </summary>
public class MyVirtualizingElement(Func<Control> initializer) : Control
{
    private static readonly ConditionalWeakTable<Panel, ViewportTracker> Trackers = new();
    private Control? _realControl;
    private ViewportTracker? _tracker;
    private int _index = -1;

    /// <summary>是否在离屏后回收真实控件。默认关闭，保持原有懒加载行为。</summary>
    public bool RecycleOffscreen { get; init; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Track(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Untrack();
        base.OnDetachedFromVisualTree(e);
    }

    private void Track(Control child)
    {
        if (child.Parent is not Panel panel) return;
        _tracker = Trackers.GetValue(panel, static parent => new ViewportTracker(parent));
        _tracker.Add(this);
    }

    private void Untrack()
    {
        _tracker?.Remove(this);
        _tracker = null;
    }

    private void OnRealAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        Track((Control)sender!);
    }

    private void OnRealDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        Untrack();
    }

    /// <summary>真实控件被回收时触发，用于释放图片等资源。</summary>
    public event Action<Control>? Recycled;

    /// <summary>实例化此控件，并在父级 Panel 中替换自己的位置。</summary>
    public virtual Control Init()
    {
        if (_realControl is not null)
            return _realControl;

        var element = initializer();
        _realControl = element;
        if (RecycleOffscreen)
        {
            element.AttachedToVisualTree += OnRealAttached;
            element.DetachedFromVisualTree += OnRealDetached;
        }

        if (Parent is null)
            return element;
        if (Parent is not Panel panel)
            throw new Exception("MyVirtualizingElement 的父级必须是一个 Panel");

        var index = FindIndex(panel, this);
        if (index >= 0)
            panel.Children[index] = element;
        return element;
    }

    private int FindIndex(Panel panel, Control child)
    {
        if ((uint)_index >= (uint)panel.Children.Count
            || !ReferenceEquals(panel.Children[_index], child))
            _index = panel.Children.IndexOf(child);
        return _index;
    }

    private void Recycle(Panel panel, Control real)
    {
        if (real.IsKeyboardFocusWithin || real.Parent != panel)
            return;

        Recycled?.Invoke(real);
        var index = FindIndex(panel, real);
        if (index < 0)
            return;

        if (panel is StackPanel { Orientation: Orientation.Vertical } or WaterfallPanel)
            Height = Math.Max(0d, real.DesiredSize.Height - Margin.Top - Margin.Bottom);

        real.AttachedToVisualTree -= OnRealAttached;
        real.DetachedFromVisualTree -= OnRealDetached;
        Untrack();
        _realControl = null;
        panel.Children[index] = this;
    }

    /// <summary>获取实例化后的控件；若尚未实例化则立即实例化。</summary>
    public static Control TryInit(Control element)
    {
        return element is MyVirtualizingElement virtualizing ? virtualizing.Init() : element;
    }

    private sealed class ViewportTracker(Panel panel)
    {
        private readonly HashSet<MyVirtualizingElement> _realized = [];
        private readonly List<MyVirtualizingElement> _recycle = [];
        private int _count;
        private bool _updating;
        private ScrollViewer? _viewer;

        public void Add(MyVirtualizingElement row)
        {
            if (row._realControl is not null)
                _realized.Add(row);
            if (++_count != 1)
                return;
            _viewer = panel.FindAncestorOfType<ScrollViewer>();
            panel.LayoutUpdated += Update;
        }

        public void Remove(MyVirtualizingElement row)
        {
            _realized.Remove(row);
            if (--_count != 0)
                return;
            panel.LayoutUpdated -= Update;
            _viewer = null;
        }

        private void Update(object? sender, EventArgs e)
        {
            if (_updating || !panel.IsEffectivelyVisible || !panel.IsArrangeValid)
                return;
            var viewport = new Rect(panel.Bounds.Size);
            var viewer = _viewer;
            if (viewer is not null)
            {
                if (viewer.TranslatePoint(default, panel) is not { } origin)
                    return;
                viewport = new Rect(origin, viewer.Viewport);
            }

            _updating = true;
            try
            {
                if (viewer is not null)
                    foreach (var row in _realized)
                    {
                        if (!row.RecycleOffscreen
                            || row._realControl is not { IsArrangeValid: true } real)
                            continue;
                        var margin = Math.Max(viewport.Height, real.Bounds.Height);
                        if (!viewport.Inflate(new Thickness(0, margin)).Intersects(real.Bounds))
                            _recycle.Add(row);
                    }

                var ordered = panel is StackPanel
                    {
                        Orientation: Orientation.Vertical, Spacing: >= 0
                    }
                    or WrapPanel { Orientation: Orientation.Horizontal, LineSpacing: >= 0 };
                var start = ordered ? FirstVisible(viewport.Top) : 0;
                for (var i = start; i < panel.Children.Count; i++)
                {
                    var child = panel.Children[i];
                    if (!child.IsVisible)
                        continue;
                    if (ordered
                        && LayoutInformation.GetPreviousArrangeBounds(child)?.Top
                        >= viewport.Bottom)
                        break;
                    if (child is MyVirtualizingElement row
                        && child.Bounds is { Width: > 0.5, Height: > 0.5 }
                        && (viewer is null || viewport.Intersects(child.Bounds)))
                    {
                        row._index = i;
                        row.Init();
                    }
                }

                foreach (var row in _recycle)
                    if (row._realControl is { } real)
                        row.Recycle(panel, real);
            }
            finally
            {
                _recycle.Clear();
                _updating = false;
            }
        }

        private int FirstVisible(double top)
        {
            var low = 0;
            var high = panel.Children.Count;
            while (low < high)
            {
                var mid = low + (high - low) / 2;
                var child = panel.Children[mid];
                if (!child.IsVisible
                    || !child.IsArrangeValid
                    || LayoutInformation.GetPreviousArrangeBounds(child) is not { } slot)
                    return low;
                if (slot.Bottom <= top)
                    low = mid + 1;
                else
                    high = mid;
            }

            return low;
        }
    }
}

/// <summary>懒加载占位控件的泛型形式。</summary>
public class MyVirtualizingElement<T>(
    Func<T> initializer)
    : MyVirtualizingElement(initializer) where T : Control
{
    public override T Init()
    {
        return (T)base.Init();
    }

    public static implicit operator T(MyVirtualizingElement<T> virtualized)
    {
        return virtualized.Init();
    }
}