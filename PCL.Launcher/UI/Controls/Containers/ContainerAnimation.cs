using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PCL.UI.Controls;

/// <summary>
///     容器类控件共用的动画判定与取值辅助。
///     把“已加载、存在 TopLevel、未被页面切换抑制”的判定集中到一处；
///     动画关闭时统一走瞬时赋值。
/// </summary>
internal static class ContainerAnimation
{
    internal static readonly IEasing LeftEntrance = new EntranceEasing(
        5d / 25d,
        300d / 200d,
        EasePower.Weak);

    internal static readonly IEasing RightEntrance = new EntranceEasing(
        5d / 16d,
        350d / 250d,
        EasePower.Middle);

    private sealed class EntranceEasing(
        double initialShare,
        double speed,
        EasePower power) : Easing
    {
        private readonly FluentEaseOut _initial = new();
        private readonly BackEaseWithPowerOut _overshoot = new(power);

        protected override double EaseCore(double progress)
        {
            return initialShare * _initial.Ease(progress * speed)
                + (1d - initialShare) * _overshoot.Ease(progress);
        }
    }

    /// <summary>动画总开关。</summary>
    internal static bool IsEnabled => AnimationService.IsEnabled;

    /// <summary>控件当前是否适合播放动画：已加载、存在 TopLevel、未被页面切换抑制、动画未关闭。</summary>
    internal static bool CanAnimate(Control control)
    {
        return CanAnimatePage(control)
            && !AnimationService.IsSuspended;
    }

    /// <summary>页面级显式动画：只检查动画总开关/加载状态，不受 AnimationService.BeginControl 抑制。</summary>
    internal static bool CanAnimatePage(Control control)
    {
        return IsEnabled
            && control.IsLoaded
            && TopLevel.GetTopLevel(control) is not null;
    }

    internal static bool IsOutsideViewport(
        Control control,
        ScrollViewer? scroll,
        bool includeAbove = true)
    {
        if (scroll is not { IsArrangeValid: true, Bounds.Height: > 0 }
            || !control.IsArrangeValid
            || control.Bounds.Height <= 0)
            return false;

        for (var parent = control.GetVisualParent();
             parent != scroll;
             parent = parent.GetVisualParent())
            if (parent is null or Layoutable { IsArrangeValid: false })
                return false;

        if (control.TranslatePoint(default, scroll) is not { } origin) return false;
        return origin.Y > scroll.Bounds.Height + 16
            || (includeAbove && origin.Y + control.Bounds.Height < -16);
    }

    /// <summary>把画刷转成可插值的颜色；非纯色画刷按透明处理。</summary>
    internal static NColor ColorOf(IBrush? brush)
    {
        return brush is ISolidColorBrush
            ? new NColor(brush)
            : new NColor(0d, 0d, 0d, 0d);
    }

    /// <summary>按资源键取页面主题画刷并转成可插值的颜色。</summary>
    internal static NColor ThemeColor(StyledElement element, string key, IBrush fallback)
    {
        return ColorOf(ContainerTheme.Brush(element, key, fallback));
    }

    /// <summary>确保控件使用 <see cref="ScaleTransform" />，返回可读写的缩放对象。</summary>
    internal static ScaleTransform EnsureScale(
        Visual visual,
        double scaleX = 1d,
        double scaleY = 1d)
    {
        if (visual.RenderTransform is ScaleTransform scale)
            return scale;

        scale = new ScaleTransform(scaleX, scaleY);
        visual.RenderTransformOrigin = RelativePoint.Center;
        visual.RenderTransform = scale;
        return scale;
    }

    /// <summary>确保控件使用 <see cref="RotateTransform" />，返回可读写的旋转对象。</summary>
    internal static RotateTransform EnsureRotate(Visual visual, double angle = 0d)
    {
        if (visual.RenderTransform is RotateTransform rotate)
            return rotate;

        rotate = new RotateTransform(angle);
        visual.RenderTransformOrigin = RelativePoint.Center;
        visual.RenderTransform = rotate;
        return rotate;
    }
}