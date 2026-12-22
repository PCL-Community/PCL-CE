using Avalonia.Controls;
using Avalonia.Media;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Core;

namespace PCL.Core.UI.Background;

/// <summary>
///     彩色背景渐变在主题切换时的颜色过渡：直接驱动当前已挂到面板上的渐变画刷，
///     让各停止点从此刻可见的颜色同步过渡到目标主题色。
/// </summary>
internal static class BackgroundGradientTransition
{
    /// <summary>过渡时长（毫秒），与 MyCard 的主题色动画（ThemeColorTime）保持一致。</summary>
    internal const int DurationMilliseconds = 300;

    internal const string AnimationKey = "Background Gradient Color";

    /// <summary>
    ///     尝试启动过渡；当前无法动画（动画关闭、被抑制、面板尚未挂载、当前背景不是同结构渐变画刷）时返回
    ///     <see langword="false" />，由调用方直接写入目标画刷。
    /// </summary>
    internal static bool TryStart(Panel formPan, LinearGradientBrush target)
    {
        if (!AnimationService.IsEnabled
            || AnimationService.IsSuspended
            || !formPan.IsLoaded
            || TopLevel.GetTopLevel(formPan) is null
            || formPan.Background is not LinearGradientBrush current
            || current.GradientStops.Count == 0
            || current.GradientStops.Count != target.GradientStops.Count)
            return false;

        // 先停掉上一段同名过渡，再从画刷此刻停留的颜色继续；快速来回切换时不会先跳回旧主题色。
        AnimationService.CancelAnimationByName(AnimationKey);

        var targetColors = new Color[target.GradientStops.Count];
        for (var i = 0; i < targetColors.Length; i++)
            targetColors[i] = target.GradientStops[i].Color;

        AnimationService.Run(
            new List<IAnimation>
            {
                new GradientColorAnimation(current, targetColors, DurationMilliseconds),
                new ActionAnimation(
                    () =>
                    {
                        // 以新画刷收尾：终点与主题计算的原始颜色完全一致，且不会被后续过渡误改。
                        if (ReferenceEquals(formPan.Background, current))
                            formPan.Background = target;
                    },
                    true)
            },
            AnimationKey);
        return true;
    }

    /// <summary>停止可能仍在进行的渐变过渡；调用方随后直接写入目标背景。</summary>
    internal static void Cancel()
    {
        AnimationService.CancelAnimationByName(AnimationKey);
    }
}
