using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Motion;
using PCL.Core.UI.Theme;

namespace PCL.Core.UI.Controls;

/// <summary>通用分段选择控件：等宽内容项、滑动选中块、鼠标与键盘选择。 文本、图标和具体业务由调用方通过 <see cref="Items" /> 提供。</summary>
public sealed class SegmentedControl : UserControl
{
    public delegate void SelectionChangedEventHandler(
        SegmentedControl sender,
        int index,
        bool raiseByMouse);

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<SegmentedControl, int>(
            nameof(SelectedIndex),
            defaultBindingMode: BindingMode.TwoWay);

    private static int _uuidSeed;
    /// <summary>与顶栏主标签胶囊一致的运动模型：保留默认行程/回收节奏，仅调小横向拉伸幅度。</summary>
    private static readonly LeadingEdgeStretchMotion IndicatorMotion = new(
        minimumDistanceStretch: 0.015d,
        maximumAmplitudeDistance: 100d);
    /// <summary>滑块动画基准时长（毫秒），与顶栏主标签一致，实际时长按全局动画速度缩放。</summary>
    private const int IndicatorDurationMilliseconds = 720;
    /// <summary>轨道、滑块底色随主题切换的过渡时长（毫秒），与其他控件的主题色过渡一致。</summary>
    private const int ThemeTransitionMilliseconds = 300;
    /// <summary>滑块外发光的模糊半径、扩散半径与不透明度（0-255）。</summary>
    private const double GlowBlur = 4d;
    private const double GlowSpread = 0d;
    private const byte GlowAlpha = 0x77;
    private readonly string _indicatorKey;
    private readonly TranslateTransform _indicatorTransform;
    private readonly ScaleTransform _indicatorScale;

    private readonly Dictionary<SegmentedItem, EventHandler<PointerPressedEventArgs>>
        _itemHandlers = [];

    private readonly Border _panBack;
    private readonly Border _panSelect;
    private readonly UniformGrid _segmentHost;

    private bool _animateNextSelection;
    private SegmentedItem? _targetItem;
    private Rect _targetBounds;
    private double _layoutWidth;

    public SegmentedControl()
    {
        _indicatorKey = $"SegmentedControl Indicator {Interlocked.Increment(ref _uuidSeed)}";

        _segmentHost = new UniformGrid
        {
            Columns = 3
        };

        _panSelect = new Border
        {
            Width = 0d,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(5d),
            IsHitTestVisible = false
        };
        // 先以控件中心缩放、再平移；位移量始终是原始像素，拉伸只沿运动轴展开。
        (_indicatorTransform, _indicatorScale) = LeadingEdgeStretchTransforms.Prepare(_panSelect);
        _panSelect.Bind(
            Border.BackgroundProperty,
            new DynamicResourceExtension("ColorBrushWhite"));

        // 轨道与内部 Grid 都不裁剪，否则滑块的外发光会在轨道边缘被切掉。
        _panBack = new Border
        {
            Height = 28d,
            Padding = new Thickness(2d),
            CornerRadius = new CornerRadius(6d),
            ClipToBounds = false
        };
        _panBack.Bind(
            Border.BackgroundProperty,
            new DynamicResourceExtension("ColorBrush8"));
        // 两个 Border 在 C# 中构造，无法在 XAML 里写 Transitions；深浅色或主题色切换时底色与发光颜色平滑过渡。
        var themeTransition = TimeSpan.FromMilliseconds(ThemeTransitionMilliseconds);
        _panSelect.Transitions = new Transitions
        {
            new BrushTransition { Property = Border.BackgroundProperty, Duration = themeTransition },
            new BoxShadowsTransition { Property = Border.BoxShadowProperty, Duration = themeTransition }
        };
        _panBack.Transitions = new Transitions
        {
            new BrushTransition { Property = Border.BackgroundProperty, Duration = themeTransition }
        };
        UpdateGlow();

        var grid = new Grid();
        grid.Children.Add(_panSelect);
        grid.Children.Add(_segmentHost);
        _panBack.Child = grid;
        Content = _panBack;

        MinHeight = 28d;
        Focusable = true;
        // UserControl 默认 ClipToBounds=true，会把滑块的向外发光裁掉；轨道与内部 Grid 均不裁剪，仅由本控件放开。
        ClipToBounds = false;

        Items.CollectionChanged += OnItemsChanged;
        Loaded += (_, _) =>
        {
            UpdateVisuals();
            UpdateIndicator(false);
        };
        _panBack.SizeChanged += (_, _) => UpdateIndicator(false);
        Unloaded += (_, _) =>
        {
            AnimationService.CancelAnimationByName(_indicatorKey);
            _targetItem = null;
            _layoutWidth = 0d;
        };
    }

    public ObservableCollection<SegmentedItem> Items { get; } = [];

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetCurrentValue(SelectedIndexProperty, value);
    }

    public event SelectionChangedEventHandler? SelectionChanged;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ThemeService.ColorModeChanged += OnThemeModeChanged;
        ThemeService.ColorThemeChanged += OnColorThemeChanged;
        UpdateGlow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ThemeService.ColorModeChanged -= OnThemeModeChanged;
        ThemeService.ColorThemeChanged -= OnColorThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeModeChanged(bool isDarkMode, ColorTheme theme)
    {
        UpdateGlow();
    }

    private void OnColorThemeChanged(ColorTheme theme)
    {
        UpdateGlow();
    }

    /// <summary>
    ///     滑块外发光跟随当前主题色（<c>ColorObject3</c>），颜色变化由原生
    ///     <see cref="BoxShadowsTransition" /> 平滑过渡；资源缺失时退回默认强调色。
    /// </summary>
    private void UpdateGlow()
    {
        object? resource = null;
        if (!this.TryFindResource("ColorObject3", out resource)
            && Application.Current is { } application)
            application.TryFindResource("ColorObject3", out resource);
        var accent = resource switch
        {
            Color color => color,
            ISolidColorBrush { Color: var brushColor } => brushColor,
            _ => Colors.DodgerBlue
        };

        _panSelect.BoxShadow = new BoxShadows(
            new BoxShadow
            {
                OffsetX = 0d,
                OffsetY = 0d,
                Blur = GlowBlur,
                Spread = GlowSpread,
                Color = Color.FromArgb(GlowAlpha, accent.R, accent.G, accent.B),
                IsInset = false
            });
    }

    /// <summary>设置当前选项。由页面同步外部状态时使用，不触发 <see cref="SelectionChanged" />。</summary>
    public void Select(int index, bool animate)
    {
        var maxIndex = Math.Max(0, Items.Count - 1);
        index = Math.Clamp(index, 0, maxIndex);
        if (SelectedIndex == index)
        {
            UpdateVisuals();
            UpdateIndicator(animate);
            return;
        }

        _animateNextSelection = animate;
        SetCurrentValue(SelectedIndexProperty, index);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != SelectedIndexProperty) return;

        UpdateVisuals();
        UpdateIndicator(_animateNextSelection);
        _animateNextSelection = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Items.Count == 0)
        {
            base.OnKeyDown(e);
            return;
        }

        if (e.Key is Key.Left or Key.Up)
        {
            SelectFromUser((SelectedIndex + Items.Count - 1) % Items.Count);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Right or Key.Down)
        {
            SelectFromUser((SelectedIndex + 1) % Items.Count);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var (item, handler) in _itemHandlers)
            item.PointerPressed -= handler;
        _itemHandlers.Clear();
        _segmentHost.Children.Clear();

        for (var index = 0; index < Items.Count; index++)
        {
            var itemIndex = index;
            var item = Items[index];
            EventHandler<PointerPressedEventArgs> handler = (_, args) =>
            {
                if (!args.GetCurrentPoint(item).Properties.IsLeftButtonPressed) return;
                Focus();
                SelectFromUser(itemIndex);
                args.Handled = true;
            };
            item.PointerPressed += handler;
            _itemHandlers[item] = handler;
            _segmentHost.Children.Add(item);
        }

        _segmentHost.Columns = Math.Max(1, Items.Count);
        var maxIndex = Math.Max(0, Items.Count - 1);
        if (SelectedIndex > maxIndex)
        {
            _animateNextSelection = false;
            SetCurrentValue(SelectedIndexProperty, maxIndex);
            return;
        }

        UpdateVisuals();
        UpdateIndicator(false);
    }

    private void SelectFromUser(int index)
    {
        if (index == SelectedIndex)
        {
            UpdateIndicator(true);
            return;
        }

        _animateNextSelection = true;
        SetCurrentValue(SelectedIndexProperty, index);
        SelectionChanged?.Invoke(this, index, true);
    }

    private void UpdateVisuals()
    {
        for (var index = 0; index < Items.Count; index++)
            Items[index].Classes.Set("selected", index == SelectedIndex);
    }

    private void UpdateIndicator(bool animate)
    {
        if (!IsLoaded || Items.Count == 0) return;

        var index = Math.Clamp(SelectedIndex, 0, Items.Count - 1);
        var item = Items[index];
        var bounds = item.Bounds;
        if (bounds.Width <= 0d) return;

        var canAnimate = animate && CanAnimate();
        // 同一目标且几何未变（重复点击当前项、布局事件重复回调）：不打断正在播放的动画。
        if (canAnimate && _targetItem == item && _targetBounds == bounds)
            return;

        // 不同目标切选，且能读到上一次的可见位姿（包括动画尚未结束时快速连续切换）：从当前位姿接续拉伸动画。
        if (canAnimate
            && _targetItem is not null
            && _targetItem != item
            && TryReadCurrentVisibleSpan(out var fromPosition, out var fromLength))
        {
            StartStretch(item, bounds, fromPosition, fromLength);
            return;
        }

        // 首次出现、同一目标仅因重排改变几何、动画关闭或控件不可动画：直接落到静止目标。
        Snap(item, bounds);
    }

    /// <summary>读取滑块当前实际可见的静止基准：横向左缘与宽度（不含额外拉伸）。</summary>
    private bool TryReadCurrentVisibleSpan(out double position, out double length)
    {
        position = 0d;
        length = 0d;
        var layoutWidth = _layoutWidth;
        if (layoutWidth <= 0d)
            return false;

        // 变换值由 UI 线程逐帧写入，直接读取即当前可见状态。
        // 使用上次赋给滑块的目标布局宽度，而不是 Bounds.Width：同一 UI 回合快速连续切选时布局可能尚未更新。
        length = layoutWidth * _indicatorScale.ScaleX;
        position = layoutWidth * 0.5d + _indicatorTransform.X - length * 0.5d;
        return double.IsFinite(position) && double.IsFinite(length) && length > 0d;
    }

    /// <summary>停止所有动画并把滑块精确落到目标矩形（无过渡）。</summary>
    private void Snap(SegmentedItem item, Rect bounds)
    {
        AnimationService.CancelAnimationByName(_indicatorKey);
        _layoutWidth = bounds.Width;
        _panSelect.Width = bounds.Width;
        _indicatorTransform.X = bounds.X;
        _indicatorTransform.Y = 0d;
        _indicatorScale.ScaleX = 1d;
        _indicatorScale.ScaleY = 1d;
        _targetItem = item;
        _targetBounds = bounds;
    }

    /// <summary>
    ///     横向“前缘滑动 + 后缘拉伸回收”：前缘沿行程曲线精确滑向新项并停靠，
    ///     多出的长度只向后缘展开并在到站后收回；滑块布局宽度直接改为目标项宽度，
    ///     起始宽度与位姿由变换组表达。
    /// </summary>
    private void StartStretch(SegmentedItem item, Rect bounds, double fromPosition, double fromLength)
    {
        _layoutWidth = bounds.Width;
        _panSelect.Width = bounds.Width;
        _targetItem = item;
        _targetBounds = bounds;

        // 先把变换组写成与动画第 0 帧一致的起始位姿，避免布局宽度生效后、首个帧回调前闪现旧值。
        var fromCenter = fromPosition + fromLength * 0.5d;
        _indicatorTransform.X = fromCenter - bounds.Width * 0.5d;
        _indicatorTransform.Y = 0d;
        _indicatorScale.ScaleX = fromLength / bounds.Width;
        _indicatorScale.ScaleY = 1d;

        var animation = new LeadingEdgeStretchSpanAnimation(
            IndicatorMotion,
            _indicatorTransform,
            _indicatorScale,
            fromPosition,
            fromLength,
            0d,
            bounds.X,
            bounds.Width,
            0d,
            IndicatorDurationMilliseconds);
        AnimationService.Run(animation, _indicatorKey);
    }

    private bool CanAnimate()
    {
        return AnimationService.IsEnabled
            && IsLoaded
            && TopLevel.GetTopLevel(this) is not null
            && !AnimationService.IsSuspended;
    }
}
