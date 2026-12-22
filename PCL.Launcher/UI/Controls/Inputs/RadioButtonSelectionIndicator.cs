using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using PCL.Core.UI.Animation.Motion;
using PCL.Core.UI.Animation;

namespace PCL.UI.Controls;

/// <summary>标题栏与筛选胶囊共用的滑动选中块。</summary>
internal sealed class RadioButtonSelectionIndicator
{
    /// <summary>
    ///     顶栏主标签选中胶囊的运动模型：保留默认的行程/回收节奏，仅把拉伸幅度调小。
    ///     相邻标签（宽约 75～105px、中心间距约 85～115px）的峰值伸长约 3～4.3px；
    ///     超长行程时的峰值相对伸长量封顶约 4.17%（105px 宽的标签约 4.4px）。
    /// </summary>
    private static readonly LeadingEdgeStretchMotion TitleTabMotion = new(
        minimumDistanceStretch: 0.015d,
        maximumAmplitudeDistance: 100d);

    /// <summary>顶栏胶囊的动画基准时长（毫秒），实际时长还会按全局动画速度缩放。</summary>
    private const int TitleTabDurationMilliseconds = 720;

    private readonly Panel _buttons;
    private readonly Border _indicator;
    private readonly Visual _coordinateHost;
    private readonly bool _stretch;
    private readonly TranslateTransform _transform = new();
    private readonly string _animationKey = $"RadioButton Indicator {InputTheme.NewUuid()}";
    private ScaleTransform? _scale;
    private MyRadioButton? _target;
    private Rect _bounds;

    // 合成器动画的起点参数与时间戳：客户端属性读不到合成线程正在求值的中间状态，
    // 中断重定向时用同一模型按经过时间推算当前可见位姿，保证连续接续。
    private long _compositorStartedAt;
    private TimeSpan _compositorDuration;
    private double _layoutWidth;
    private double _fromPosition;
    private double _fromLength;
    private double _fromTop;
    private double _toPosition;
    private double _toLength;
    private double _toTop;

    /// <param name="buttons">承载单选按钮的容器。</param>
    /// <param name="indicator">选中指示块。</param>
    /// <param name="coordinateHost">用于换算按钮位置的坐标宿主。</param>
    /// <param name="stretch">为 true 时启用横向“前缘滑动 + 后缘拉伸回收”模式（仅顶栏主标签选中胶囊）。</param>
    public RadioButtonSelectionIndicator(Panel buttons, Border indicator, Visual coordinateHost, bool stretch = false)
    {
        _buttons = buttons;
        _indicator = indicator;
        _coordinateHost = coordinateHost;
        _stretch = stretch;
        if (stretch)
        {
            // 变换组：先以控件中心缩放（RenderTransformOrigin=Center），再平移；位移量始终是原始像素。
            _scale = new ScaleTransform(1d, 1d);
            var group = new TransformGroup();
            group.Children.Add(_scale);
            group.Children.Add(_transform);
            _indicator.RenderTransformOrigin = RelativePoint.Center;
            _indicator.RenderTransform = group;
            // 拉伸模式固定靠左：宽度随目标标签变化时左缘保持在容器的局部原点，中心位置完全由变换表达。
            _indicator.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            _indicator.RenderTransform = _transform;
        }
        _indicator.VerticalAlignment = VerticalAlignment.Top;
        _indicator.IsVisible = false;
        _buttons.Loaded += (_, _) => Update();
        _buttons.LayoutUpdated += (_, _) => Update();
        _buttons.Unloaded += (_, _) => Reset();
    }

    public void Update()
    {
        var target = _buttons.Children.OfType<MyRadioButton>()
            .FirstOrDefault(button => button.Checked && button.IsVisible);
        if (target is null)
        {
            Reset();
            return;
        }
        if (target.Bounds.Width <= 0d
            || target.TranslatePoint(default, _coordinateHost) is not { } point)
            return;
        var bounds = new Rect(point, target.Bounds.Size);
        if (_stretch)
        {
            UpdateStretch(target, bounds);
            return;
        }
        // 比较目标几何而非动画中的位移，避免布局事件反复重启动画。
        if (_target == target && _bounds == bounds)
            return;
        var animate = _target is not null && _target != target && InputAnimation.CanAnimate(_buttons);
        _target = target;
        _bounds = bounds;
        _indicator.Width = bounds.Width;
        _indicator.IsVisible = true;

        if (OperatingSystem.IsWindows()
            && ElementComposition.GetElementVisual(_indicator) is { } visual)
        {
            // 首访页面同步构建/套模板期间，选中块仍由合成线程连续采样。
            var destination = new Vector3D(bounds.X, bounds.Y, 0d);
            var duration = AnimationService.ScaleDuration(TimeSpan.FromMilliseconds(240));
            if (animate && duration > TimeSpan.Zero)
            {
                var slide = visual.Compositor.CreateVector3DKeyFrameAnimation();
                slide.InsertExpressionKeyFrame(0f, "this.StartingValue");
                slide.InsertKeyFrame(1f, destination, new Avalonia.Animation.Easings.QuadraticEaseOut());
                slide.Duration = duration;
                slide.StopBehavior = AnimationStopBehavior.SetToFinalValue;
                visual.StartAnimation(nameof(CompositionVisual.Translation), slide);
            }
            else
            {
                visual.StopAnimation(nameof(CompositionVisual.Translation));
                visual.Translation = destination;
            }
        }
        else
        {
            SlideTo(_indicator, _transform, bounds, _animationKey, animate);
        }
    }

    /// <summary>
    ///     顶栏选中胶囊的横向拉伸模式。基准宽度随行程由旧标签宽过渡到新标签宽，
    ///     额外伸长只向后缘展开、前缘沿行程精确到达目标。Windows 用合成器关键帧驱动
    ///     <see cref="CompositionVisual.Translation" /> 与 <see cref="CompositionVisual.Scale" />；
    ///     其他平台或拿不到合成视觉时用变换组逐帧回调，两条路径几何一致。
    /// </summary>
    private void UpdateStretch(MyRadioButton target, Rect bounds)
    {
        // 同一目标且几何未变（布局事件重复回调）：不打断正在播放的动画。
        if (_target == target && _bounds == bounds)
            return;

        var canAnimate = InputAnimation.CanAnimate(_buttons);
        var sameTarget = _target == target;
        var hadTarget = _target is not null;
        double fromPosition, fromLength, fromTop;
        bool animate;
        if (hadTarget && canAnimate && !sameTarget
            && TryReadCurrentVisibleSpan(out var currentPosition, out var currentLength, out var currentTop))
        {
            // 不同目标切选：从当前可见位姿接续（包括动画尚未结束时的快速连续切换）。
            fromPosition = currentPosition;
            fromLength = currentLength;
            fromTop = currentTop;
            animate = true;
        }
        else
        {
            // 首次出现、同一目标仅因重排改变几何（窗口缩放/语言切换）、或已禁用动画：直接停在静止目标。
            fromPosition = bounds.X;
            fromLength = bounds.Width;
            fromTop = bounds.Y;
            animate = false;
        }

        _target = target;
        _bounds = bounds;
        // 指标块布局尺寸固定为目标标签宽高；缩放与平移负责表达中间位姿和拉伸。
        // 必须在读取旧可见位姿之后再更新 Width：逐帧路径用上一次的布局宽度换算当前可见长度。
        _indicator.Width = bounds.Width;
        _indicator.Height = bounds.Height;
        _indicator.IsVisible = true;
        _layoutWidth = bounds.Width;

        if (!animate)
        {
            Snap(bounds);
            return;
        }

        if (OperatingSystem.IsWindows()
            && ElementComposition.GetElementVisual(_indicator) is { } visual)
        {
            StartCompositorStretch(visual, fromPosition, fromLength, fromTop, bounds);
        }
        else if (_scale is not null)
        {
            StartTransformStretch(fromPosition, fromLength, fromTop, bounds);
        }
        else
        {
            Snap(bounds);
        }
    }

    /// <summary>读取当前实际可见的静止基准：横向左缘、宽度与纵向平移。</summary>
    private bool TryReadCurrentVisibleSpan(out double position, out double length, out double top)
    {
        position = 0d;
        length = 0d;
        top = 0d;
        if (_target is null || _bounds.Width <= 0d)
            return false;

        if (_compositorStartedAt != 0L)
        {
            // 合成器动画由合成线程采样，客户端属性不是中间值；用同一模型按经过时间还原可见位姿。
            var elapsed = Stopwatch.GetElapsedTime(_compositorStartedAt);
            var progress = _compositorDuration > TimeSpan.Zero
                ? Math.Clamp(elapsed.TotalMilliseconds / _compositorDuration.TotalMilliseconds, 0d, 1d)
                : 1d;
            var span = TitleTabMotion.EvaluateSpan(progress, _fromPosition, _fromLength, _toPosition, _toLength);
            length = span.RestLength * span.ScaleAlongMotion;
            position = span.Center - length * 0.5d;
            top = _fromTop + (_toTop - _fromTop) * TitleTabMotion.EvaluateTravel(progress);
            return double.IsFinite(position) && double.IsFinite(length) && length > 0d;
        }

        if (_scale is null)
            return false;

        // 逐帧变换组路径：变换值由 UI 线程逐帧写入，直接读取即当前可见状态。
        // 使用上次赋给指示块的目标布局宽度，而不是 _indicator.Bounds.Width：
        // 同一 UI 回合里快速连续切选时 Bounds 可能还没经过布局更新，而缩放比例已按上一次的目标宽度换算。
        var layoutWidth = _layoutWidth;
        if (layoutWidth <= 0d)
            return false;
        length = layoutWidth * _scale.ScaleX;
        position = layoutWidth * 0.5d + _transform.X - length * 0.5d;
        top = _transform.Y;
        return double.IsFinite(position) && double.IsFinite(length) && length > 0d;
    }

    /// <summary>停止所有动画并把可见状态精确落到目标矩形（首次出现/动画关闭/同目标几何变化）。</summary>
    private void Snap(Rect bounds)
    {
        AnimationService.CancelAnimationByName(_animationKey);
        _layoutWidth = bounds.Width;

        if (OperatingSystem.IsWindows()
            && ElementComposition.GetElementVisual(_indicator) is { } visual)
        {
            // Windows 上位移与缩放全部交给合成视觉，RenderTransform 必须保持恒等，避免叠加变换。
            ResetFallbackTransforms();
            visual.StopAnimation(nameof(CompositionVisual.Translation));
            visual.StopAnimation(nameof(CompositionVisual.Scale));
            visual.CenterPoint = default;
            WriteDirectly(visual, nameof(CompositionVisual.Scale), new Vector3D(1d, 1d, 1d), new Vector3D(1d, 1d, 2d));
            WriteDirectly(
                visual,
                nameof(CompositionVisual.Translation),
                new Vector3D(bounds.X, bounds.Y, 0d),
                new Vector3D(bounds.X, bounds.Y, 1d));
            // 合成视觉的直接赋值不会回写到客户端字段；把当前可见位姿记录为已到站的目标静止态，
            // 下次切选时 TryReadCurrentVisibleSpan 才能读到新位置，而不是逐帧变换组的旧值。
            _fromPosition = _toPosition = bounds.X;
            _fromLength = _toLength = bounds.Width;
            _fromTop = _toTop = bounds.Y;
            _compositorDuration = TimeSpan.Zero;
            _compositorStartedAt = Stopwatch.GetTimestamp();
        }
        else
        {
            _compositorStartedAt = 0L;
            _transform.X = bounds.X;
            _transform.Y = bounds.Y;
            if (_scale is not null)
            {
                _scale.ScaleX = 1d;
                _scale.ScaleY = 1d;
            }
        }
    }

    private void ResetFallbackTransforms()
    {
        _transform.X = 0d;
        _transform.Y = 0d;
        if (_scale is not null)
        {
            _scale.ScaleX = 1d;
            _scale.ScaleY = 1d;
        }
    }

    /// <summary>
    ///     向合成视觉写入直接值。客户端会缓存上次直接赋的值，若该值与目标相同则直接赋值是空操作；
    ///     但合成器上的属性可能正由被中断的动画驱动，必须强制把最终值重新下发。
    ///     两次赋值都在同一 UI 回合内完成，只会合并提交最终值，中间占位值不会被渲染。
    /// </summary>
    private static void WriteDirectly(CompositionVisual visual, string propertyName, Vector3D value, Vector3D placeholder)
    {
        if (propertyName == nameof(CompositionVisual.Scale))
        {
            visual.Scale = placeholder;
            visual.Scale = value;
        }
        else
        {
            visual.Translation = placeholder;
            visual.Translation = value;
        }
    }

    /// <summary>Windows：预采样模型为合成器关键帧，由合成线程在首访页面卡顿时继续推进。</summary>
    private void StartCompositorStretch(
        CompositionVisual visual,
        double fromPosition,
        double fromLength,
        double fromTop,
        Rect bounds)
    {
        var duration = AnimationService.ScaleDuration(TimeSpan.FromMilliseconds(TitleTabDurationMilliseconds));
        if (duration <= TimeSpan.Zero)
        {
            Snap(bounds);
            return;
        }

        ResetFallbackTransforms();
        var layoutWidth = bounds.Width;
        var compositor = visual.Compositor;
        var translation = compositor.CreateVector3DKeyFrameAnimation();
        var scale = compositor.CreateVector3DKeyFrameAnimation();
        const int steps = 72;
        for (var i = 0; i <= steps; i++)
        {
            var key = (float)i / steps;
            var progress = (double)i / steps;
            var span = TitleTabMotion.EvaluateSpan(progress, fromPosition, fromLength, bounds.X, bounds.Width);
            var visualLength = span.RestLength * span.ScaleAlongMotion;
            var top = fromTop + (bounds.Y - fromTop) * TitleTabMotion.EvaluateTravel(progress);
            // CenterPoint 为默认的零：合成器以视觉左上角为缩放原点，随后叠加 Translation。
            // 左缘 = Translation.X，视觉宽度 = 布局宽度 × Scale.X；按中心与可见长度反推两者。
            var translationX = span.Center - visualLength * 0.5d;
            var scaleX = visualLength / layoutWidth;
            translation.InsertKeyFrame(key, new Vector3D(translationX, top, 0d), new Avalonia.Animation.Easings.LinearEasing());
            scale.InsertKeyFrame(key, new Vector3D(scaleX, 1d, 1d), new Avalonia.Animation.Easings.LinearEasing());
        }

        // StartAnimation 会替换同属性上的旧动画；不先 Stop，避免连续切选时旧动画的清理覆盖刚提交的新关键帧。
        visual.CenterPoint = default;
        foreach (var animation in new KeyFrameAnimation[] { translation, scale })
        {
            animation.Duration = duration;
            animation.StopBehavior = AnimationStopBehavior.SetToFinalValue;
        }
        visual.StartAnimation(nameof(CompositionVisual.Translation), translation);
        visual.StartAnimation(nameof(CompositionVisual.Scale), scale);

        _fromPosition = fromPosition;
        _fromLength = fromLength;
        _fromTop = fromTop;
        _toPosition = bounds.X;
        _toLength = bounds.Width;
        _toTop = bounds.Y;
        _compositorDuration = duration;
        _compositorStartedAt = Stopwatch.GetTimestamp();
        _layoutWidth = layoutWidth;
    }

    /// <summary>非 Windows / 无合成视觉：以变换组逐帧回调播放同一模型。</summary>
    private void StartTransformStretch(double fromPosition, double fromLength, double fromTop, Rect bounds)
    {
        // 逐帧适配器由时钟采样，内部已按全局动画速度换算实际时间跨度；
        // 因此这里只能用未缩放的总时长判断是否瞬时，并把原始时长交给它（避免速度被缩放两次）。
        var duration = AnimationService.ScaleDuration(TimeSpan.FromMilliseconds(TitleTabDurationMilliseconds));
        if (duration <= TimeSpan.Zero || _scale is null)
        {
            Snap(bounds);
            return;
        }
        AnimationService.CancelAnimationByName(_animationKey);
        _compositorStartedAt = 0L;
        // 指示块布局宽度刚改为新标签宽；先把变换组写成与动画第 0 帧一致的起始位姿，避免下一帧回调前闪现旧值。
        var fromCenter = fromPosition + fromLength * 0.5d;
        _transform.X = fromCenter - bounds.Width * 0.5d;
        _transform.Y = fromTop;
        _scale.ScaleX = fromLength / bounds.Width;
        _scale.ScaleY = 1d;
        var animation = new LeadingEdgeStretchSpanAnimation(
            TitleTabMotion,
            _transform,
            _scale,
            fromPosition,
            fromLength,
            fromTop,
            bounds.X,
            bounds.Width,
            bounds.Y,
            TitleTabDurationMilliseconds);
        AnimationService.Run(animation, _animationKey);
    }

    internal static void SlideTo(
        Visual indicator,
        TranslateTransform transform,
        Rect targetBounds,
        string animationKey,
        bool animate,
        int time = 240)
    {
        AnimationService.CancelAnimationByName(animationKey);
        var deltaX = targetBounds.X - transform.X;
        var deltaY = targetBounds.Y - transform.Y;
        if (animate && (Math.Abs(deltaX) >= 0.1d || Math.Abs(deltaY) >= 0.1d))
            AnimationService.Run(
                new List<IAnimation>
                {
                    new TranslateXAnimation(indicator, deltaX, time, ease: new FluentEaseOut(EasePower.Weak)),
                    new TranslateYAnimation(indicator, deltaY, time, ease: new FluentEaseOut(EasePower.Weak))
                },
                animationKey);
        else
        {
            transform.X = targetBounds.X;
            transform.Y = targetBounds.Y;
        }
    }

    private void Reset()
    {
        AnimationService.CancelAnimationByName(_animationKey);
        if (_stretch)
        {
            _compositorStartedAt = 0L;
            _layoutWidth = 0d;
            ResetFallbackTransforms();
            if (OperatingSystem.IsWindows()
                && ElementComposition.GetElementVisual(_indicator) is { } visual)
            {
                visual.StopAnimation(nameof(CompositionVisual.Translation));
                visual.StopAnimation(nameof(CompositionVisual.Scale));
            }
        }
        _indicator.IsVisible = false;
        _target = null;
        _bounds = default;
    }
}
