using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PCL.Core.App.Localization;
using PCL.Core.UI.Hints;

namespace PCL.UI.Controls;

/// <summary>
///     按钮族（AN-3c）动画接线的共用辅助。
///     集中“是否播放动画”的判断：控件已加载、存在 TopLevel、未被页面切换抑制，
///     且动画服务未关闭（<c>Config.Debug.AnimationSpeed = 0</c> 时直接落到终值，
///     而不是让引擎把动画拉长 10 倍）。颜色统一从核心 <c>ColorBrush*</c> 动态资源解析，
///     不在控件里写死颜色。
/// </summary>
internal static class ButtonAnimation
{
    /// <summary>主题切换时背景/边框颜色过渡的统一时长（毫秒），与 MyCard 等保持一致。</summary>
    internal const int ThemeColorTime = 300;

    /// <summary>动画总开关，与 <see cref="AnimationService" /> 使用同一份配置。</summary>
    internal static bool IsEnabled => AnimationService.IsEnabled;

    /// <summary>控件当前是否适合播放动画。</summary>
    internal static bool CanAnimate(Control control)
    {
        return IsEnabled
            && control.IsLoaded
            && TopLevel.GetTopLevel(control) is not null
            && !AnimationService.IsSuspended;
    }

    /// <summary>生成带控件编号的动画组名，避免同一控件的状态动画互相踩踏。</summary>
    internal static string Name(string prefix, int uuid)
    {
        return $"{prefix} {uuid}";
    }

    /// <summary>把资源键解析为可插值颜色；资源缺失或非纯色画刷时返回 <c>null</c>。</summary>
    internal static NColor? ThemeColor(StyledElement element, string key)
    {
        return !element.TryFindResource(key, out var resource) || resource is null
            ? null
            : ToColor(resource);
    }

    private static NColor? ToColor(object? resource)
    {
        return resource switch
        {
            ISolidColorBrush brush => new NColor(brush.Color),
            Color color => new NColor(color),
            NColor color => color,
            _ => null
        };
    }

    /// <summary>读取控件当前颜色，非纯色画刷按透明处理。</summary>
    internal static NColor ColorOf(AvaloniaObject target, AvaloniaProperty property)
    {
        return target.GetValue(property) switch
        {
            ISolidColorBrush brush => new NColor(brush.Color),
            Color color => new NColor(color),
            NColor color => color,
            _ => new NColor(0d, 0d, 0d, 0d)
        };
    }

    /// <summary>
    ///     把颜色动画到目标值；<paramref name="animate" /> 为 <c>false</c> 或资源缺失时直接赋终值。
    /// </summary>
    internal static void ApplyColor(
        Control control,
        AvaloniaProperty property,
        string key,
        NColor? literal,
        int time,
        bool animate,
        string name,
        IEasing? ease = null)
    {
        animate = animate && CanAnimate(control);
        var target = literal;
        if (target is null && control.TryFindResource(key, out var resource))
        {
            if (!animate && resource is ISolidColorBrush { Opacity: 1d, Transform: null } brush)
            {
                AnimationService.CancelAnimationByName(name);
                control.SetValue(property, brush);
                return;
            }

            target = ToColor(resource);
        }

        if (target is null)
        {
            AnimationService.CancelAnimationByName(name);
            control.ClearValue(property);
            return;
        }

        if (animate)
        {
            var delta = target.Value - ColorOf(control, property);
            if (Math.Abs(delta.A) < 0.001d
                && Math.Abs(delta.R) < 0.001d
                && Math.Abs(delta.G) < 0.001d
                && Math.Abs(delta.B) < 0.001d)
            {
                // 已经到位：停掉可能仍在进行的反向过渡并写入终值，避免颜色继续走向旧目标。
                AnimationService.CancelAnimationByName(name);
                control.SetValue(property, new SolidColorBrush((Color)target));
                return;
            }

            AnimationService.Run(
                new ColorAnimation(control, property, delta, time, ease: ease),
                name);
            return;
        }

        AnimationService.CancelAnimationByName(name);
        control.SetValue(property, new SolidColorBrush((Color)target));
    }

    /// <summary>读取控件当前的缩放比例（非 <see cref="ScaleTransform" /> 时按 1 处理）。</summary>
    internal static double CurrentScale(Visual visual)
    {
        return visual.RenderTransform is ScaleTransform transform ? transform.ScaleX : 1d;
    }

    /// <summary>直接设置控件缩放，供动画关闭时立即落到终值。</summary>
    internal static void SetScale(Visual visual, double scale)
    {
        visual.RenderTransformOrigin = RelativePoint.Center;
        if (visual.RenderTransform is ScaleTransform transform)
        {
            transform.ScaleX = scale;
            transform.ScaleY = scale;
            return;
        }

        visual.RenderTransform = new ScaleTransform(scale, scale);
    }

    private static readonly string[] SpinIcons =
        ["refresh-cw", "refresh-ccw", "rotate-cw", "rotate-ccw"];

    private static readonly string[] RefreshIcons = ["refresh-cw", "refresh-ccw"];

    /// <summary>初始化/刷新类图标点击后转一圈（顺时针，<c>*-ccw</c> 逆时针）。</summary>
    internal static void AnimateSpin(Control icon, string name, string? svgIcon)
    {
        var iconName = svgIcon?.Split('/')[^1];
        if (iconName is null || !SpinIcons.Contains(iconName))
            return;

        if (!CanAnimate(icon))
        {
            if (RefreshIcons.Contains(iconName))
                HintService.Show(Hints.Success(Lang.Text("Event.Refresh.Success"), false));
            return;
        }

        if (icon.RenderTransform is RotateTransform rotate)
            rotate.Angle = 0d;

        AnimationService.Run(
            new RotateTransformAnimation(
                icon,
                iconName.EndsWith("-ccw", StringComparison.Ordinal) ? -360d : 360d,
                420,
                ease: new FluentEaseOut()),
            name);
    }

    /// <summary>以“目标值 - 当前值”的增量播放缩放动画；已到位时不做任何事。</summary>
    internal static void AnimateScale(
        Control control,
        double target,
        int time,
        string name,
        int delay = 0,
        IEasing? ease = null)
    {
        if (!CanAnimate(control))
        {
            SetScale(control, target);
            return;
        }

        var delta = target - CurrentScale(control);
        if (Math.Abs(delta) < 0.0001d)
            return;

        control.RenderTransformOrigin = RelativePoint.Center;
        AnimationService.Run(
            new ScaleTransformAnimation(control, delta, time, delay, ease),
            name);
    }
}
