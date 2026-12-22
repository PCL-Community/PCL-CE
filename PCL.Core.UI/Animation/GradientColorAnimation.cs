using Avalonia.Media;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Easings;

namespace PCL.Core.UI.Animation;

/// <summary>
///     渐变画刷的颜色过渡动画：保持渐变结构不变，把每个停止点的颜色从当前值同时过渡到目标值。
///     进度逐帧写入停止点的颜色，插值方式与 <see cref="ColorAnimation" /> 一致，在 scRGB 线性空间逐通道过渡。
///     与 <see cref="ColorAnimation" /> 相同，默认使用 <see cref="LinearEasing" />。
///     瞬时模式下不会驱动帧回调，调用方需在动画不可用时直接写入终态。
/// </summary>
public sealed class GradientColorAnimation : FromToAnimationBase<double>
{
    private readonly GradientStop[] _stops;
    private readonly NColor[] _from;
    private readonly NColor[] _to;

    /// <summary>创建作用于既有渐变画刷的颜色过渡动画。</summary>
    /// <param name="brush">要过渡的画刷；动画会直接更新其停止点的颜色。</param>
    /// <param name="targetColors">与 <paramref name="brush" /> 的停止点一一对应的目标颜色。</param>
    /// <param name="time">过渡时长（毫秒）。</param>
    /// <param name="ease">缓动函数；为 <see langword="null" /> 时使用线性缓动。</param>
    public GradientColorAnimation(
        LinearGradientBrush brush,
        IReadOnlyList<Color> targetColors,
        int time = 300,
        IEasing? ease = null)
    {
        ArgumentNullException.ThrowIfNull(brush);
        ArgumentNullException.ThrowIfNull(targetColors);

        _stops = brush.GradientStops.ToArray();
        if (_stops.Length == 0)
            throw new ArgumentException("渐变画刷至少需要一个停止点。", nameof(brush));
        if (targetColors.Count != _stops.Length)
            throw new ArgumentException("目标颜色数量必须与渐变停止点数量一致。", nameof(targetColors));

        _from = new NColor[_stops.Length];
        _to = new NColor[_stops.Length];
        for (var i = 0; i < _stops.Length; i++)
        {
            _from[i] = new NColor(_stops[i].Color);
            _to[i] = new NColor(targetColors[i]);
        }

        // 颜色由 ComputeNextFrame 按时间进度直接写入；这里声明首尾相同的绝对范围，
        // 与 LeadingEdgeStretchAnimation 一致，避免基类把进度值当作颜色目标写回。
        ValueType = AnimationValueType.Absolute;
        From = 0d;
        HasFrom = true;
        To = 0d;
        Duration = TimeSpan.FromMilliseconds(Math.Max(1, time));
        Easing = ease ?? LinearEasing.Shared;
    }

    public override IAnimationFrame? ComputeNextFrame(IAnimatable target)
    {
        var progress = (float)SampleEasedProgress();
        var colors = new Color[_stops.Length];
        for (var i = 0; i < _stops.Length; i++)
            colors[i] = (_from[i] + (_to[i] - _from[i]) * progress).ToColor();

        return new ActionAnimationFrame(() =>
        {
            for (var i = 0; i < colors.Length; i++)
                _stops[i].Color = colors[i];
        });
    }
}
