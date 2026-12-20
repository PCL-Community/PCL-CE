using Avalonia.Media;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Motion;

namespace PCL.UI.Animation;

/// <summary>前缘滑动并沿轴向拉伸回收时所沿的坐标轴。</summary>
internal enum StretchAxis
{
    /// <summary>沿 X 轴运动（横向滑块、标签栏下划线等）。</summary>
    Horizontal,

    /// <summary>沿 Y 轴运动（竖向列表项、侧栏指示条等）。</summary>
    Vertical
}

/// <summary>
///     把与方向无关的 <see cref="LeadingEdgeStretchMotion" /> 施加到 Avalonia 控件变换上的适配器。
///     <para>
///         适配器只负责几何映射：按进度取样前缘行程与沿运动轴的相对伸长量，沿 <see cref="StretchAxis" />
///         换算为二维平移与单轴缩放。运动轴上的缩放比例 = 1 + 伸长量，另一轴恒为 1，平移的另一分量恒为 0。
///     </para>
///     <para>
///         控件的 RenderTransform 需为 <see cref="TransformGroup" />，依次包含 <see cref="ScaleTransform" /> 与
///         <see cref="TranslateTransform" />（先以中心为原点缩放、再平移），且 RenderTransformOrigin 为 Center；
///         平移量始终是原始像素，不会被缩放放大。若希望沿斜线运动，可在外层容器上设置旋转，
///         让控件在自身局部坐标系内始终沿水平或竖直轴运动，适配器无需感知旋转。
///     </para>
/// </summary>
internal class LeadingEdgeStretchAnimation : FromToAnimationBase<double>
{
    /// <summary>默认时长（毫秒）：由前缘行程与后缘回收共同用尽，不回弹。</summary>
    internal const int DefaultDurationMilliseconds = 460;

    private readonly LeadingEdgeStretchMotion _motion;
    private readonly TranslateTransform _translate;
    private readonly ScaleTransform _scale;
    private readonly StretchAxis _axis;
    private readonly double _fromCenter;
    private readonly double _toCenter;
    private readonly double _extentAlongMotion;
    private readonly double _fromStretch;

    /// <summary>创建沿指定轴从 <paramref name="fromCenter" /> 到 <paramref name="toCenter" /> 的拉伸位移动画。</summary>
    /// <param name="motion">运动模型（前缘行程、拉伸与回收曲线）。</param>
    /// <param name="translate">负责位移的平移变换。</param>
    /// <param name="scale">负责缩放的变换；运动轴按模型缩放，另一轴恒为 1。</param>
    /// <param name="axis">运动轴。</param>
    /// <param name="fromCenter">起点处形状中心在运动轴上的坐标（像素）。</param>
    /// <param name="toCenter">终点处形状中心在运动轴上的坐标（像素）。</param>
    /// <param name="extentAlongMotion">形状静止时沿运动轴的尺寸（像素），例如竖条为高度、横条为宽度；决定拉伸幅度。</param>
    /// <param name="durationMilliseconds">总时长（毫秒）。</param>
    /// <param name="fromStretch">
    ///     起点处已经具有的相对伸长量（缩放比例 − 1，默认 0 表示从静止长度开始）。
    ///     用于在上一次动画尚未结束时重新指定目标：新动画从当前的拉伸状态接续，而不是先复位到未拉伸的长度。
    /// </param>
    internal LeadingEdgeStretchAnimation(
        LeadingEdgeStretchMotion motion,
        TranslateTransform translate,
        ScaleTransform scale,
        StretchAxis axis,
        double fromCenter,
        double toCenter,
        double extentAlongMotion,
        int durationMilliseconds = DefaultDurationMilliseconds,
        double fromStretch = 0d)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(scale);
        if (axis is not (StretchAxis.Horizontal or StretchAxis.Vertical))
            throw new ArgumentOutOfRangeException(nameof(axis));
        if (!double.IsFinite(fromCenter) || !double.IsFinite(toCenter))
            throw new ArgumentOutOfRangeException(nameof(fromCenter), "起点与终点坐标必须是有限值。");
        if (!double.IsFinite(extentAlongMotion) || extentAlongMotion <= 0d)
            throw new ArgumentOutOfRangeException(nameof(extentAlongMotion), "沿运动轴的尺寸必须是正的有限值。");
        if (!double.IsFinite(fromStretch) || fromStretch < 0d)
            throw new ArgumentOutOfRangeException(nameof(fromStretch), "起点的相对伸长量必须是非负有限值。");

        _motion = motion;
        _translate = translate;
        _scale = scale;
        _axis = axis;
        _fromCenter = fromCenter;
        _toCenter = toCenter;
        _extentAlongMotion = extentAlongMotion;
        _fromStretch = fromStretch;

        // 位置与缩放由 ComputeNextFrame 按时间进度直接写入；
        // 这里声明首尾相同的绝对范围，使瞬时模式下落到终值而不会残留中间状态。
        ValueType = AnimationValueType.Absolute;
        From = 0d;
        HasFrom = true;
        To = 0d;
        Duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMilliseconds));
    }

    /// <summary>本次动画使用的运动模型。</summary>
    internal LeadingEdgeStretchMotion Motion => _motion;

    /// <summary>起点到终点的直线距离（像素）。</summary>
    internal double Distance => Math.Abs(_toCenter - _fromCenter);

    /// <summary>本次动画沿用的轴。</summary>
    internal StretchAxis Axis => _axis;

    /// <summary>起点处已经具有的相对伸长量（缩放比例 − 1）。</summary>
    internal double FromStretch => _fromStretch;

    public override IAnimationFrame? ComputeNextFrame(IAnimatable target)
    {
        var progress = SampleEasedProgress();
        var frame = EvaluateFrame(progress);

        return new ActionAnimationFrame(() =>
        {
            _translate.X = frame.Translate.X;
            _translate.Y = frame.Translate.Y;
            _scale.ScaleX = frame.ScaleX;
            _scale.ScaleY = frame.ScaleY;
        });
    }

    /// <summary>
    ///     计算给定进度下写入控件的平移与缩放：只沿运动轴平移、缩放，另一轴保持原位与原长。
    ///     平移量与旧实现一致，是形状中心在运动轴上的绝对位置（即该轴 TranslateTransform 的值），
    ///     因此调用方启动前需先把起点坐标写入平移变换；静止时最终停在 <c>toCenter</c>。
    /// </summary>
    internal LeadingEdgeStretchFrame EvaluateFrame(double progress)
    {
        var halfExtent = _extentAlongMotion * 0.5d;
        LeadingEdgeStretchPose pose;
        if (_fromStretch <= 0d)
        {
            pose = _motion.EvaluatePose(progress, _fromCenter, _toCenter, halfExtent);
        }
        else
        {
            // 起点并非静止长度：先把已伸长的部分从起点中心剥离出来，得到“有效静止中心”，
            // 使运动前缘（向下运动时为下缘、向上运动时为上缘）从当前的可见前缘出发，
            // 以与普通动画完全相同的行程曲线到达终点的静止前缘；中心位置再由前缘反推。
            // 这样进度 0 恰好复现传入的可见中心与伸长量，进度 0 → 1 时前缘与长度都连续变化。
            // 方向由目标中心相对当前可见中心的位置决定：向下运动时下缘是前缘，向上运动时上缘是前缘；
            // 先按该方向把继承的伸长量折算成“等效静止中心”，使前缘从当前的可见前缘出发。
            var direction = _toCenter >= _fromCenter ? 1d : -1d;
            var effectiveFrom = _fromCenter + direction * halfExtent * _fromStretch;
            var delta = _toCenter - effectiveFrom;
            var distance = Math.Abs(delta);
            var sample = _motion.Sample(progress, distance, _extentAlongMotion);
            // 继承的伸长量随行程同步收回，到站时刚好归零；新一段行程自身的拉伸按模型叠加。
            var stretch = _fromStretch * (1d - sample.Travel) + sample.Stretch;
            var center = effectiveFrom + delta * sample.Travel - direction * halfExtent * stretch;
            pose = new LeadingEdgeStretchPose(center, 1d + stretch);
        }

        return _axis == StretchAxis.Horizontal
            ? new LeadingEdgeStretchFrame(new Avalonia.Vector(pose.Center, 0d), pose.ScaleAlongMotion, 1d)
            : new LeadingEdgeStretchFrame(new Avalonia.Vector(0d, pose.Center), 1d, pose.ScaleAlongMotion);
    }
}

/// <summary>拉伸位移动画某一帧写入控件的平移量与两轴缩放比例。</summary>
/// <param name="Translate">写入平移变换的向量（像素）：只含运动轴分量，为形状中心在该轴上的位置。</param>
/// <param name="ScaleX">X 轴缩放比例。</param>
/// <param name="ScaleY">Y 轴缩放比例。</param>
internal readonly record struct LeadingEdgeStretchFrame(Avalonia.Vector Translate, double ScaleX, double ScaleY);
