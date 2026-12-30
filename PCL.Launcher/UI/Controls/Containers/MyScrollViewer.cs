using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Core.Platform;
using PCL.Core.UI.Animation.Clock;
using PCL.Platform;
using PCL.Views.Shell;

namespace PCL.UI.Controls;

/// <summary>
///     PCL 滚动容器。滚轮按 300 ms 减速动画改变垂直偏移（macOS采取直接跟手触控板的形式），<see cref="DeltaMult" /> 为倍率；
///     模板见 <c>UI/Styles/Controls/ScrollBars.axaml</c>，垂直与水平滚动条均为 <see cref="MyScrollBar" />。
/// </summary>
public class MyScrollViewer : ScrollViewer
{
    private const double WheelScrollStep = 120d; // 一个滚轮刻度对应的像素数
    private const int WheelAnimationTime = 300;
    private const int GestureSafetyTime = 3000; // 漏收手指抬起事件时的兜底回弹时间（单位是ms）

    private static WeakReference<MyScrollViewer>? _activePreciseViewer;
    private static bool? _scrollPhaseMonitorReady;

    public static readonly StyledProperty<Thickness> ScrollBarMarginProperty =
        AvaloniaProperty.Register<MyScrollViewer, Thickness>(nameof(ScrollBarMargin));

    private WindowBase? _window;
    private bool _isRestoringFocus;
    private ScrollContentPresenter? _scrollPresenter;
    private MyScrollBar? _verticalScrollBar;
    private MyScrollBar? _horizontalScrollBar;
    private readonly ElasticOverscroll _Overscroll;
    private readonly DispatcherTimer _GestureSafetyTimer;
    private bool _momentumBounced;
    private ulong _lastPreciseTimestamp;
    private static readonly FluentEaseOut WheelEasing = new((EasePower)6);
    private readonly List<WheelMotion> _motions = [];
    private AvaloniaRenderingClock? _wheelClock;

    private readonly record struct WheelMotion(
        double Delta,
        double Duration,
        long Start,
        double Applied = 0);

    public MyScrollViewer()
    {
        ContainerTheme.AttachStyles(this);
        _Overscroll = new ElasticOverscroll(this);
        _GestureSafetyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(GestureSafetyTime) };
        _GestureSafetyTimer.Tick += (_, _) =>
        {
            _GestureSafetyTimer.Stop();
            _Overscroll.Release();
        };

        // 隧道阶段处理滚轮，抢在内容控件之前
        AddHandler(PointerWheelChangedEvent, OnPreviewPointerWheel, RoutingStrategies.Tunnel);
        ScrollChanged += OnScrollChanged;

        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty)
                NotifyBackButtonRefresh();
            else if (change.Property == HorizontalSnapPointsTypeProperty
                     || change.Property == VerticalSnapPointsTypeProperty
                     || change.Property == HorizontalSnapPointsAlignmentProperty
                     || change.Property == VerticalSnapPointsAlignmentProperty)
                _scrollPresenter?.SetCurrentValue(change.Property, change.NewValue);
        };
    }

    public double DeltaMult { get; set; } = 1d;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _verticalScrollBar = e.NameScope.Find<MyScrollBar>("PART_VerticalScrollBar");
        _horizontalScrollBar = e.NameScope.Find<MyScrollBar>("PART_HorizontalScrollBar");
        _scrollPresenter = e.NameScope.Find<ScrollContentPresenter>("PART_ScrollContentPresenter");
        if (_scrollPresenter is not null)
        {
            CopySnapSetting(HorizontalSnapPointsTypeProperty);
            CopySnapSetting(VerticalSnapPointsTypeProperty);
            CopySnapSetting(HorizontalSnapPointsAlignmentProperty);
            CopySnapSetting(VerticalSnapPointsAlignmentProperty);
        }

        _Overscroll.Attach(_scrollPresenter, _verticalScrollBar);
        return;

        void CopySnapSetting(AvaloniaProperty property)
        {
            if (IsSet(property)) _scrollPresenter.SetCurrentValue(property, GetValue(property));
        }
    }

    public Thickness ScrollBarMargin
    {
        get => GetValue(ScrollBarMarginProperty);
        set => SetValue(ScrollBarMarginProperty, value);
    }

    private double MaximumOffset => Math.Max(0d, Extent.Height - Viewport.Height);

    /// <summary>
    ///     焦点控件通过 <see cref="ScrollViewer.BringIntoViewOnFocusChange" /> 附加属性关闭了自动滚动时
    ///     （例如 <see cref="MySlider" />），不把该控件滚入视野；其余控件保持滚入视野的默认行为。
    /// </summary>
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        if (e.Source is Control source && !GetBringIntoViewOnFocusChange(source))
            return;

        if (_isRestoringFocus)
            return;

        base.OnGotFocus(e);
    }

    /// <summary>按像素增量滚动垂直偏移；动画关闭或控件未加载时直接落到目标位置。</summary>
    public void PerformVerticalOffsetDelta(double delta)
    {
        var target = delta * DeltaMult;
        var current = Offset.Y;

        if (!ContainerAnimation.CanAnimate(this))
        {
            _SetVerticalOffset(Math.Clamp(current + target, 0d, MaximumOffset));
            return;
        }

        if (target == 0d
            || (_motions.Count == 0
                && Math.Clamp(current + target, 0d, MaximumOffset) == current))
            return;
        var duration = AnimationService.ScaleDuration(TimeSpan.FromMilliseconds(WheelAnimationTime));
        _motions.Add(new WheelMotion(target, duration.TotalSeconds, Stopwatch.GetTimestamp()));
        if (_wheelClock is null)
        {
            _wheelClock = new AvaloniaRenderingClock(int.MaxValue);
            _wheelClock.Tick += AdvanceWheel;
        }

        _wheelClock.Start();
    }

    private void AdvanceWheel(object? sender, long frame)
    {
        var now = Stopwatch.GetTimestamp();
        var maximum = MaximumOffset;
        var current = Offset.Y;
        var offset = current;
        var remaining = 0d;
        var reversing = false;
        for (var i = _motions.Count - 1; i >= 0; i--)
        {
            var motion = _motions[i];
            var elapsed = Stopwatch.GetElapsedTime(motion.Start, now).TotalSeconds;
            var done = elapsed >= motion.Duration;
            var applied = done ? motion.Delta : motion.Delta * WheelEasing.Ease(elapsed / motion.Duration);
            offset = Math.Clamp(offset + (applied - motion.Applied), 0d, maximum);
            if (done)
                _motions.RemoveAt(i);
            else
            {
                var rest = motion.Delta - applied;
                reversing |= remaining * rest < 0d;
                remaining += rest;
                _motions[i] = motion with
                {
                    Applied = applied
                };
            }
        }

        if (_motions.Count > 0
            && !reversing
            && UseLayoutRounding
            && Content is not ILogicalScrollable { IsLogicalScrollEnabled: true })
        {
            var target = Math.Clamp(offset + remaining, 0d, maximum);
            var scale = LayoutHelper.GetLayoutScale(this);
            if (LayoutHelper.RoundLayoutValue(offset, scale)
                == LayoutHelper.RoundLayoutValue(target, scale))
            {
                offset = target;
                _motions.Clear();
            }
        }

        if (_motions.Count == 0) _wheelClock?.Stop();
        if (offset != current) _SetVerticalOffset(offset);
    }

    private void CancelWheel()
    {
        _motions.Clear();
        _wheelClock?.Stop();
    }

    private void OnPreviewPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || e.Delta.Y == 0d || Extent.Height - Viewport.Height <= 0d)
            return;

        // 下拉列表等浮层的滚轮不穿透到下方页面
        if (e.Source is Visual source
            && !ReferenceEquals(TopLevel.GetTopLevel(source), TopLevel.GetTopLevel(this)))
            return;

        for (var current = e.Source as Visual;
             current is not null;
             current = current.GetVisualParent())
            if (current is ComboBox { IsDropDownOpen: true } or CheckBox
                || (current is ComboBoxItem item
                    && !ReferenceEquals(item.FindAncestorOfType<MyScrollViewer>(), this)))
                return;

        // 内层滚动容器还有滚动空间时交给它
        if (IsInnerScrollSource(e))
            return;

        // macOS 触控板跟手滚动，保留系统惯性
        var gestures = _ScrollGestures;
        if (gestures.TryGetCurrent(out var native) && native.HasPreciseDeltas)
        {
            e.Handled = true;
            _HandlePreciseScroll(-e.Delta.Y * gestures.PreciseDeltaScale * DeltaMult, native, e.Timestamp);
            Tooltip.Dismiss();
            return;
        }

        var offset = Offset.Y;
        var target = offset - e.Delta.Y * WheelScrollStep * DeltaMult;
        if (Math.Clamp(target, 0d, MaximumOffset) != offset)
            _verticalScrollBar?.NotifyScrolled();
        e.Handled = true;
        PerformVerticalOffsetDelta(-e.Delta.Y * WheelScrollStep);

        Tooltip.Dismiss();
    }

    private void _HandlePreciseScroll(double delta, ScrollGestureInfo native, ulong timestamp)
    {
        var interval = Math.Clamp(timestamp - _lastPreciseTimestamp, 4d, 50d);
        _lastPreciseTimestamp = timestamp;
        if (_activePreciseViewer is null)
            _activePreciseViewer = new WeakReference<MyScrollViewer>(this);
        else
            _activePreciseViewer.SetTarget(this);
        _Overscroll.SetViewport(Viewport.Height);
        _GestureSafetyTimer.Stop();
        _GestureSafetyTimer.Start();

        if (!ContainerAnimation.CanAnimate(this)
            || !_EnsureScrollPhaseMonitor()
            || (native.Phase == ScrollGesturePhase.None && !native.IsMomentum))
        {
            CancelWheel();
            _Overscroll.Reset();
            _SetVerticalOffset(Math.Clamp(Offset.Y + delta, 0d, MaximumOffset));
            return;
        }

        if (native.IsMomentum)
        {
            // 手指如果抬起时仍在拉伸则先回弹；回弹期间丢弃剩余惯性，避免内容被继续推出边界
            if (_Overscroll.IsStretched) _momentumBounced = true;
            _Overscroll.Release();
            if (_momentumBounced || _Overscroll.IsSpringRunning) return;
        }
        else
        {
            _momentumBounced = false;
            _Overscroll.Grab();
        }

        CancelWheel();
        if (_Overscroll.IsStretched)
        {
            delta = _Overscroll.ContinueStretch(delta);
            if (delta == 0d) return;
        }

        var target = Offset.Y + delta;
        var clamped = Math.Clamp(target, 0d, MaximumOffset);
        _SetVerticalOffset(clamped);
        if (target == clamped) return;

        if (native.IsMomentum)
        {
            _momentumBounced = true;
            _Overscroll.Bounce(delta / interval * 1000d);
        }
        else
        {
            _Overscroll.StartStretch(target - clamped);
        }
    }

    // 这边是因为手指抬起是零增量事件，Avalonia 不会派发，只能从系统监视器得知
    private static bool _EnsureScrollPhaseMonitor()
    {
        if (_scrollPhaseMonitorReady is { } ready) return ready;

        var gestures = _ScrollGestures;
        ready = gestures.EnsurePhaseTracking();
        if (ready)
            gestures.PhaseChanged += info =>
            {
                if (_activePreciseViewer?.TryGetTarget(out var viewer) == true)
                    viewer._OnScrollPhaseChanged(info);
            };
        _scrollPhaseMonitorReady = ready;
        return ready;
    }

    private static IScrollGestureService _ScrollGestures =>
        ApplicationRuntime.GetService<IScrollGestureService>() ?? UnsupportedScrollGestureService.Instance;

    internal static double PreciseWheelScale =>
        _ScrollGestures.TryGetCurrent(out var gesture) && gesture.HasPreciseDeltas
            ? _ScrollGestures.PreciseDeltaScale
            : 0d;

    private void _OnScrollPhaseChanged(ScrollGestureInfo info)
    {
        if ((info.Phase & (ScrollGesturePhase.Ended | ScrollGesturePhase.Cancelled)) == 0
            && (info.MomentumPhase & ScrollGesturePhase.Ended) == 0)
            return;

        if (_Overscroll.IsStretched) _momentumBounced = true;
        _Overscroll.Release();
    }

    private void _RebaseOverscroll()
    {
        var shown = _Overscroll.Shown;
        var offset = Offset.Y;
        if (shown < 0d || offset <= 0d || offset >= MaximumOffset) return;
        if (shown == 0d && !_Overscroll.IsSpringRunning && !_momentumBounced) return;

        _momentumBounced = false;
        _Overscroll.Reset();
        if (shown > 0d) _SetVerticalOffset(Math.Min(offset + shown, MaximumOffset));
    }

    private void _SetVerticalOffset(double offset)
    {
        Offset = new Vector(Offset.X, offset);
    }

    private bool IsInnerScrollSource(PointerWheelEventArgs e)
    {
        if (e.Source is not Visual visual)
            return false;

        for (var ancestor = visual.GetVisualParent();
             ancestor is not null;
             ancestor = ancestor.GetVisualParent())
        {
            if (ReferenceEquals(ancestor, this))
                return false;
            switch (ancestor)
            {
                case ScrollViewer inner:
                    return CanScrollVertically(inner, e.Delta.Y)
                        || (e.KeyModifiers == KeyModifiers.Shift
                            && inner.Extent.Width > inner.Viewport.Width
                            && inner.FindAncestorOfType<MyMarkdown>() is not null);
                case TextBox box:
                    return CanScrollVertically(
                        box.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(),
                        e.Delta.Y);
            }
        }

        return false;
    }

    private static bool CanScrollVertically(ScrollViewer? viewer, double deltaY)
    {
        if (viewer is null)
            return false;

        var offset = viewer.Offset.Y;
        return deltaY < 0d
            ? viewer.Extent.Height - viewer.Viewport.Height - offset > 0.5d
            : offset > 0.5d;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as WindowBase;
        if (_window is not null)
            _window.Activated += OnWindowActivated;
        // 提前安装，否则第一次手势的按下事件会漏掉
        _EnsureScrollPhaseMonitor();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window is not null)
            _window.Activated -= OnWindowActivated;
        _window = null;
        CancelWheel();
        _GestureSafetyTimer.Stop();
        _Overscroll.Reset();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        _isRestoringFocus = true;
        Dispatcher.UIThread.Post(() => _isRestoringFocus = false);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, this)) return;
        if (e.ExtentDelta.Y != 0d || e.ViewportDelta.Y != 0d)
            _RebaseOverscroll();
        if (e.OffsetDelta.Y != 0d || e.OffsetDelta.X != 0d)
        {
            if (e.OffsetDelta.Y != 0d) _verticalScrollBar?.NotifyScrolled();
            if (e.OffsetDelta.X != 0d) _horizontalScrollBar?.NotifyScrolled();
        }
    }

    private static void NotifyBackButtonRefresh()
    {
        ExtraButtonsPanel.Current?.RefreshBackButton();
    }
}
