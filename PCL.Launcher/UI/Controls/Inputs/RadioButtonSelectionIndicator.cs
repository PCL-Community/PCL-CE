using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace PCL.UI.Controls;

/// <summary>标题栏与筛选胶囊共用的滑动选中块。</summary>
internal sealed class RadioButtonSelectionIndicator
{
    private readonly Panel _buttons;
    private readonly Border _indicator;
    private readonly Visual _coordinateHost;
    private readonly TranslateTransform _transform = new();
    private readonly string _animationKey = $"RadioButton Indicator {InputTheme.NewUuid()}";
    private MyRadioButton? _target;
    private Rect _bounds;

    public RadioButtonSelectionIndicator(Panel buttons, Border indicator, Visual coordinateHost)
    {
        _buttons = buttons;
        _indicator = indicator;
        _coordinateHost = coordinateHost;
        _indicator.RenderTransform = _transform;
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
                slide.InsertKeyFrame(1f, destination, CubicBezierEasings.SelectionIndicator);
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
                    new TranslateXAnimation(
                        indicator,
                        deltaX,
                        time,
                        ease: CubicBezierEasings.SelectionIndicator),
                    new TranslateYAnimation(
                        indicator,
                        deltaY,
                        time,
                        ease: CubicBezierEasings.SelectionIndicator)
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
        _indicator.IsVisible = false;
        _target = null;
    }
}
