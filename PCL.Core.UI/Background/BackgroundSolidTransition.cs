using Avalonia.Controls;
using Avalonia.Media;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Core;

namespace PCL.Core.UI.Background;

/// <summary>
///     非彩色纯色背景在主题切换时的颜色过渡：直接对面板当前挂着的纯色画刷做插值，
///     结束后写入按新主题解析出的目标画刷。
/// </summary>
internal static class BackgroundSolidTransition
{
    /// <summary>过渡时长（毫秒），与 MyCard 的主题色动画保持一致。</summary>
    internal const int DurationMilliseconds = 300;

    internal const string AnimationKey = "Background Solid Color";

    private static int _generation;

    /// <summary>
    ///     尝试启动过渡；当前无法动画（动画关闭、被抑制、面板尚未挂载、当前背景不是纯色画刷或目标不是纯色画刷）时
    ///     返回 <see langword="false" />，由调用方直接写入目标画刷。
    /// </summary>
    internal static bool TryStart(Panel formPan, IBrush target)
    {
        if (!AnimationService.IsEnabled
            || AnimationService.IsSuspended
            || !formPan.IsLoaded
            || TopLevel.GetTopLevel(formPan) is null
            || formPan.Background is not ISolidColorBrush current
            || target is not ISolidColorBrush targetBrush)
        {
            // 无法播放过渡时也要让旧动画失效，避免它稍后在收尾回调里覆盖调用方直接写入的目标。
            Cancel();
            return false;
        }

        Cancel();
        var generation = Volatile.Read(ref _generation);

        var delta = new NColor(targetBrush) - new NColor(current.Color);
        if (Math.Abs(delta.A) < 0.001d
            && Math.Abs(delta.R) < 0.001d
            && Math.Abs(delta.G) < 0.001d
            && Math.Abs(delta.B) < 0.001d)
        {
            // 颜色已经到达目标：只替换为按新主题解析的画刷，不播放没有变化的过渡。
            formPan.Background = target;
            return true;
        }

        AnimationService.Run(
            new List<IAnimation>
            {
                new ColorAnimation(formPan, Panel.BackgroundProperty, delta, DurationMilliseconds),
                new ActionAnimation(
                    () =>
                    {
                        // 以目标画刷收尾；期间若有新的刷新或取消，则不再覆盖。
                        if (_generation == generation)
                            formPan.Background = target;
                    },
                    true)
            },
            AnimationKey);
        return true;
    }

    /// <summary>停止可能仍在进行的纯色过渡；调用方随后直接写入目标背景。</summary>
    internal static void Cancel()
    {
        Interlocked.Increment(ref _generation);
        AnimationService.CancelAnimationByName(AnimationKey);
    }
}
