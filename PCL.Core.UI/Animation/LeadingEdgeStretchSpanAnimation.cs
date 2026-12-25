using Avalonia.Media;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Motion;

namespace PCL.Core.UI.Animation;

/// <summary>
///     两端静止宽度不同的横向“前缘滑动 + 后缘拉伸回收”动画，供无法使用合成器时逐帧驱动
///     <see cref="TranslateTransform" /> 与 <see cref="ScaleTransform" />（变换组：先以控件中心缩放，再平移）。
///     <para>
///         与 <see cref="LeadingEdgeStretchAnimation" /> 的区别：这里基准长度会随前缘行程从起始宽度过渡到目标宽度，
///         缩放比例按目标布局宽度换算，因此胶囊可以从较窄的标签平滑拉伸/回缩到不同宽度的目标标签。
///     </para>
/// </summary>
public sealed class LeadingEdgeStretchSpanAnimation : FromToAnimationBase<double>
{
    private readonly LeadingEdgeStretchMotion _motion;
    private readonly TranslateTransform _translate;
    private readonly ScaleTransform _scale;
    private readonly double _fromPosition;
    private readonly double _fromLength;
    private readonly double _fromTop;
    private readonly double _toPosition;
    private readonly double _toLength;
    private readonly double _toTop;
    private readonly double _layoutWidth;

    /// <param name="motion">运动模型。</param>
    /// <param name="translate">平移变换（原始像素）。</param>
    /// <param name="scale">以控件中心为原点的缩放变换。</param>
    /// <param name="fromPosition">当前可见矩形的左缘。</param>
    /// <param name="fromLength">当前可见的静止基准宽度（不含额外拉伸）。</param>
    /// <param name="fromTop">当前可见的纵向平移。</param>
    /// <param name="toPosition">目标标签左缘。</param>
    /// <param name="toLength">目标标签宽度，同时也是指示块本次布局宽度。</param>
    /// <param name="toTop">目标纵向平移。</param>
    /// <param name="durationMilliseconds">总时长（毫秒）。</param>
    public LeadingEdgeStretchSpanAnimation(
        LeadingEdgeStretchMotion motion,
        TranslateTransform translate,
        ScaleTransform scale,
        double fromPosition,
        double fromLength,
        double fromTop,
        double toPosition,
        double toLength,
        double toTop,
        int durationMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(scale);
        if (!double.IsFinite(fromPosition) || !double.IsFinite(fromTop)
            || !double.IsFinite(fromLength) || fromLength <= 0d
            || !double.IsFinite(toPosition) || !double.IsFinite(toTop)
            || !double.IsFinite(toLength) || toLength <= 0d)
            throw new ArgumentOutOfRangeException(nameof(toLength), "位置与宽度必须是有限值，宽度必须为正。");

        _motion = motion;
        _translate = translate;
        _scale = scale;
        _fromPosition = fromPosition;
        _fromLength = fromLength;
        _fromTop = fromTop;
        _toPosition = toPosition;
        _toLength = toLength;
        _toTop = toTop;
        _layoutWidth = toLength;

        // 位置与缩放由 ComputeNextFrame 按进度写入；声明首尾相同的绝对范围，与现有适配器保持一致。
        ValueType = AnimationValueType.Absolute;
        From = 0d;
        HasFrom = true;
        To = 0d;
        Duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMilliseconds));
    }

    public override IAnimationFrame? ComputeNextFrame(IAnimatable target)
    {
        var progress = SampleEasedProgress();
        var span = _motion.EvaluateSpan(progress, _fromPosition, _fromLength, _toPosition, _toLength);
        var travel = _motion.EvaluateTravel(progress);
        var visibleLength = span.RestLength * span.ScaleAlongMotion;
        // 变换组先以布局中心缩放、再平移：可见中心 = 布局宽度/2 + translate.X，可见宽度 = 布局宽度 × scaleX。
        var translateX = span.Center - _layoutWidth * 0.5d;
        var translateY = _fromTop + (_toTop - _fromTop) * travel;
        var scaleX = visibleLength / _layoutWidth;
        return new ActionAnimationFrame(() =>
        {
            _translate.X = translateX;
            _translate.Y = translateY;
            _scale.ScaleX = scaleX;
            _scale.ScaleY = 1d;
        });
    }
}