using PCL.Core.UI.Animation.Easings;

namespace PCL.Core.UI.Animation.Motion;

/// <summary>
///     运动剖面在某一进度下的标量采样，与坐标轴、控件无关。
///     <see cref="Travel" /> 是运动前缘沿起点到终点方向已完成的行程比例（0～1，到达后不再变化）；
///     <see cref="Stretch" /> 是形状沿运动方向的相对伸长量（缩放比例 − 1，始终不小于 0）。
/// </summary>
/// <param name="Travel">前缘行程比例。</param>
/// <param name="Stretch">沿运动方向的相对伸长量。</param>
public readonly record struct LeadingEdgeStretchSample(double Travel, double Stretch)
{
    /// <summary>沿运动方向的缩放比例，静止时为 1。</summary>
    public double ScaleAlongMotion => 1d + Stretch;
}

/// <summary>
///     沿某一维坐标轴运动时的中心位置与轴向缩放比例，可直接用于水平或竖直控件。
/// </summary>
/// <param name="Center">形状中心在该轴上的位置。</param>
/// <param name="ScaleAlongMotion">沿该轴的缩放比例。</param>
public readonly record struct LeadingEdgeStretchPose(double Center, double ScaleAlongMotion);

/// <summary>
///     可同时改变静止尺寸时的轴向布局：形状沿运动方向的长度由 <see cref="RestLength" /> 过渡到新的静止长度，
///     再由 <see cref="ScaleAlongMotion" /> 叠加拉伸回收。可用于间距与宽度都会变化的指示块（如标签选中胶囊）。
/// </summary>
/// <param name="Center">形状中心在运动轴上的位置。</param>
/// <param name="ScaleAlongMotion">叠加在 <see cref="RestLength" /> 上的轴向缩放比例，静止时为 1。</param>
/// <param name="RestLength">静止基准长度（已包含尺寸过渡，但不含拉伸）。</param>
public readonly record struct LeadingEdgeStretchSpan(double Center, double ScaleAlongMotion, double RestLength);

/// <summary>
///     “前缘滑动 + 后缘拉伸回收”的运动模型，与具体控件、坐标轴和方向无关。
///     <para>
///         前缘沿 <see cref="TravelCurve" />（三次贝塞尔缓动）从起点滑到终点，只减速、不越过、不回弹；
///         形状沿运动轴拉伸后再回收，拉伸始终以前缘为锚点：
///     </para>
///     <para>
///         伸长量的上升段沿用原来的钟形曲线（约在全程 25% 处达到峰值）；前缘到站后改用一条速度单调递减、
///         加速度连续的回收曲线平稳收回原始长度。伸长量在前缘到站处一阶、二阶连续，因此后缘不会顿挫或回弹。
///     </para>
///     <para>
///         拉伸与回收的幅度与运动距离成正比：默认以 36px（侧栏相邻两项的间距）的现有幅度为锚点
///         （峰值约 1.104 倍、总伸长 2.07px），行程越长峰值伸长量与回收起始余量越大，直到 240px 处封顶
///         （峰值约 1.69 倍、总伸长 13.8px）。计算时传入形状沿运动方向的尺寸即可：竖向细条传高度，横向细条传宽度。
///     </para>
/// </summary>
public sealed class LeadingEdgeStretchMotion
{
    /// <summary>默认剖面：调校自侧栏选中标记，同样适用于横向滑块式指示条。</summary>
    public static LeadingEdgeStretchMotion Default { get; } = new();

    /// <summary>旧钟形曲线未归一化的峰值，用于把上升段归一化到峰值恰好为 1。</summary>
    private readonly double _stretchPeakShape;

    /// <summary>旧钟形拉伸权重在前缘到站处的对数斜率 d(ln weight)/dq，决定到站瞬间伸长量的收缩速度。</summary>
    private readonly double _stretchLogSlopeAtTravelEnd;

    /// <summary>旧钟形拉伸权重在到站处的二阶对数导数，用于求回收段“加速度连续”的初始曲率。</summary>
    private readonly double _stretchBellCurvatureRatio;

    /// <summary>行程曲线在终点处的二阶导数除以 <see cref="TravelEndProgress" />²，即前缘到站瞬间的加速度系数。</summary>
    private readonly double _travelEndCurvature;

    /// <summary>创建运动模型。所有方向共用同一模型，仅靠传入的进度、距离与轴向尺寸求值。</summary>
    /// <param name="travelCurve">
    ///     前缘行程曲线；三次贝塞尔缓动的纵坐标须按顺序排列且终点为 1（0 ≤ y1 ≤ y2 = 1），这样前缘只减速、
    ///     不会中途反向或在到站前突然停住；x2 须小于 1 以保证终点处曲率有限。默认 (0.25,0.70,0.30,1.00)。
    /// </param>
    /// <param name="travelEndProgress">前缘到站时的进度，之后剩余时间全部用于后缘回收；默认 0.45（约 207ms / 460ms）。</param>
    /// <param name="minimumAmplitudeDistance">幅度锚定的参考行程，默认 36px（侧栏相邻两项间距）。</param>
    /// <param name="minimumDistanceStretch">参考行程处的峰值相对伸长量，默认 14/135（高度 20px 时伸长 2.07px，约 1.104 倍）。</param>
    /// <param name="maximumAmplitudeDistance">幅度封顶所需的行程，默认 240px。</param>
    /// <param name="stretchRisePower">拉伸上升段的幂次，默认 2。</param>
    /// <param name="stretchFallPower">钟形曲线下降段的幂次，默认 6；与上升幂共同决定峰值位置。</param>
    /// <param name="settlePower">回收曲线低位幂的指数，负责收尾阶段干脆地趋稳，默认 3。</param>
    public LeadingEdgeStretchMotion(
        CubicBezierEasing? travelCurve = null,
        double travelEndProgress = 0.45d,
        double minimumAmplitudeDistance = 36d,
        double minimumDistanceStretch = 14d / 135d,
        double maximumAmplitudeDistance = 240d,
        double stretchRisePower = 2.0d,
        double stretchFallPower = 6.0d,
        double settlePower = 3.0d)
    {
        RequireFinite(travelEndProgress, nameof(travelEndProgress));
        if (travelEndProgress is <= 0d or >= 1d)
            throw new ArgumentOutOfRangeException(nameof(travelEndProgress), "前缘到站进度必须位于 (0, 1) 内。");
        RequirePositive(minimumAmplitudeDistance, nameof(minimumAmplitudeDistance));
        RequirePositive(minimumDistanceStretch, nameof(minimumDistanceStretch));
        RequirePositive(maximumAmplitudeDistance, nameof(maximumAmplitudeDistance));
        if (maximumAmplitudeDistance < minimumAmplitudeDistance)
            throw new ArgumentOutOfRangeException(nameof(maximumAmplitudeDistance), "封顶行程不能小于参考行程。");
        // 钟形拉伸权重 q^rise·(1−q)^fall 的峰值为 q = rise/(rise+fall)，要求 0 < rise < fall（峰值在全程前半段下降段存在）。
        RequirePositive(stretchRisePower, nameof(stretchRisePower));
        RequirePositive(stretchFallPower, nameof(stretchFallPower));
        if (stretchRisePower >= stretchFallPower)
            throw new ArgumentOutOfRangeException(nameof(stretchFallPower), "下降幂必须大于上升幂，钟形拉伸的峰值才位于前半程。");
        RequirePositive(settlePower, nameof(settlePower));
        if (settlePower <= 2d)
            throw new ArgumentOutOfRangeException(nameof(settlePower), "收尾幂必须大于 2，终点处的速度与加速度才能同时为零。");

        TravelCurve = travelCurve ?? new CubicBezierEasing(0.25d, 0.70d, 0.30d, 1.00d);
        // 前缘必须只朝终点靠近并平滑停靠：纵坐标须单调有序且 y2 = 1。
        // 若 y1 > y2，速度会在中途降为零以下导致前缘回退；若 y2 < 1，到站时仍有非零速度，会突然停住并令回收段加速度不连续。
        if (TravelCurve.Y1 is < 0d or > 1d || TravelCurve.Y2 != 1d || TravelCurve.Y1 > TravelCurve.Y2)
            throw new ArgumentOutOfRangeException(
                nameof(travelCurve),
                "行程曲线的纵坐标控制点必须按顺序排列且 y2 = 1（0 ≤ y1 ≤ y2 = 1），前缘才能只减速、不反向并平滑停靠。");
        // 回收曲线的曲率由行程曲线在终点处的二阶导数决定；x2 == 1 时终点处 dx/du 为 0，曲率发散，无法接续。
        var curveDx = 3d * (1d - TravelCurve.X2);
        if (curveDx <= 0d)
            throw new ArgumentOutOfRangeException(nameof(travelCurve), "行程曲线的 x2 必须小于 1，才能在终点处保证有限的曲率。");
        var curveDy = 3d * (1d - TravelCurve.Y2);
        var curveDdx = 6d * (TravelCurve.X1 - 2d * TravelCurve.X2 + 1d);
        var curveDdy = 6d * (TravelCurve.Y1 - 2d * TravelCurve.Y2 + 1d);
        var endCurvature = (curveDdy * curveDx - curveDdx * curveDy) / (curveDx * curveDx * curveDx);
        if (!double.IsFinite(endCurvature))
            throw new ArgumentOutOfRangeException(nameof(travelCurve), "行程曲线在终点处的曲率必须是有限值。");

        var peakProgress = stretchRisePower / (stretchRisePower + stretchFallPower);
        if (peakProgress >= travelEndProgress)
            throw new ArgumentOutOfRangeException(nameof(travelEndProgress), "拉伸峰值必须出现在前缘到站之前。");
        // 到站处的归一化收缩速度 beta = −(1−a)·(ln S)'(a) = fall − rise·(1−a)/a；回收曲线要求它大于收尾幂。
        var beta = (1d - travelEndProgress) * -(stretchRisePower / travelEndProgress - stretchFallPower / (1d - travelEndProgress));
        if (beta <= settlePower)
            throw new ArgumentOutOfRangeException(nameof(settlePower), "收尾幂必须小于前缘到站处的归一化收缩速度。");

        TravelEndProgress = travelEndProgress;
        MinimumAmplitudeDistance = minimumAmplitudeDistance;
        MinimumDistanceStretch = minimumDistanceStretch;
        MaximumAmplitudeDistance = maximumAmplitudeDistance;
        StretchRisePower = stretchRisePower;
        StretchFallPower = stretchFallPower;
        SettlePower = settlePower;

        StretchPerPixel = minimumDistanceStretch / minimumAmplitudeDistance;
        MaximumStretch = StretchPerPixel * maximumAmplitudeDistance;
        StretchPeakProgress = peakProgress;
        _stretchPeakShape = Math.Pow(StretchPeakProgress, stretchRisePower)
            * Math.Pow(1d - StretchPeakProgress, stretchFallPower);
        StretchAtTravelEnd = Math.Pow(travelEndProgress, stretchRisePower)
            * Math.Pow(1d - travelEndProgress, stretchFallPower) / _stretchPeakShape;
        _stretchLogSlopeAtTravelEnd = stretchRisePower / travelEndProgress - stretchFallPower / (1d - travelEndProgress);
        _stretchBellCurvatureRatio = _stretchLogSlopeAtTravelEnd * _stretchLogSlopeAtTravelEnd
            - stretchRisePower / (travelEndProgress * travelEndProgress)
            - stretchFallPower / ((1d - travelEndProgress) * (1d - travelEndProgress));
        _travelEndCurvature = endCurvature / (travelEndProgress * travelEndProgress);
    }

    /// <summary>前缘行程曲线（只负责前缘的位移节奏；拉伸与回收是独立的曲线）。</summary>
    public CubicBezierEasing TravelCurve { get; }

    /// <summary>前缘到站时的进度；之后前缘停在终点，剩余时间全部用于后缘回收。</summary>
    public double TravelEndProgress { get; }

    /// <summary>幅度锚定的参考行程（像素）；默认取侧栏相邻两项间距 36px。</summary>
    public double MinimumAmplitudeDistance { get; }

    /// <summary>参考行程处的峰值相对伸长量（默认 14/135 ≈ 0.1037）。</summary>
    public double MinimumDistanceStretch { get; }

    /// <summary>每移动 1px 增加的峰值相对伸长量。</summary>
    public double StretchPerPixel { get; }

    /// <summary>幅度封顶所需的行程（像素），默认 240px。</summary>
    public double MaximumAmplitudeDistance { get; }

    /// <summary>超长行程（≥ <see cref="MaximumAmplitudeDistance" />）时的峰值相对伸长量上限（默认约 0.6914）。</summary>
    public double MaximumStretch { get; }

    /// <summary>拉伸上升段的幂次。</summary>
    public double StretchRisePower { get; }

    /// <summary>钟形拉伸下降段的幂次，与 <see cref="StretchRisePower" /> 共同决定峰值位置。</summary>
    public double StretchFallPower { get; }

    /// <summary>回收曲线低位幂的指数，负责收尾阶段干脆地趋稳。</summary>
    public double SettlePower { get; }

    /// <summary>拉伸达到峰值时的进度（默认 25%）。</summary>
    public double StretchPeakProgress { get; }

    /// <summary>前缘到站瞬间仍未收回的伸长权重（峰值归一化为 1），即回收曲线的起点。</summary>
    public double StretchAtTravelEnd { get; }

    /// <summary>
    ///     按进度计算沿运动轴的位置与缩放比例（标量，适用于任意坐标轴或方向）。
    ///     位置由“前缘的纯行程”换算得到：先让中心沿行程曲线走，再把中心向运动反方向挪回半个伸长量，
    ///     使运动前缘恰好等于纯行程的位置；前缘到达终点后不再移动，也不会越过终点。
    /// </summary>
    /// <param name="progress">全程归一化进度（0～1）。</param>
    /// <param name="fromCenter">起点处形状中心沿运动轴的坐标。</param>
    /// <param name="toCenter">终点处形状中心沿运动轴的坐标。</param>
    /// <param name="halfExtentAlongMotion">形状静止时沿运动方向的半尺寸（例如竖条为半高、横条为半宽），必须为正。</param>
    public LeadingEdgeStretchPose EvaluatePose(double progress, double fromCenter, double toCenter, double halfExtentAlongMotion)
    {
        RequireFinite(progress, nameof(progress));
        RequireFinite(fromCenter, nameof(fromCenter));
        RequireFinite(toCenter, nameof(toCenter));
        RequirePositive(halfExtentAlongMotion, nameof(halfExtentAlongMotion));

        var delta = toCenter - fromCenter;
        var distance = Math.Abs(delta);
        var direction = Math.Sign(delta);
        var sample = Sample(progress, distance, halfExtentAlongMotion * 2d);

        // 伸长量的半幅（像素）：中心向运动反方向偏移这么多，前缘才能严格跟随纯行程。
        var centerOffset = halfExtentAlongMotion * sample.Stretch;
        var center = fromCenter + delta * sample.Travel - direction * centerOffset;
        return new LeadingEdgeStretchPose(center, sample.ScaleAlongMotion);
    }

    /// <summary>
    ///     当起点与终点的静止尺寸不相同时，计算形状中心、叠加在基准长度上的缩放比例与当前基准长度。
    ///     运动方向由两端中心的位移决定（向右）；前缘（向右时为右缘，向左时为左缘）沿行程曲线移动并停靠；
    ///     基准长度以相同的行程进度从 <paramref name="fromLength" /> 过渡到 <paramref name="toLength" />，
    ///     拉伸幅度以两端长度的较小者为参考，避免从短标签滑向长标签时被放大成不合理的长度。
    /// </summary>
    /// <param name="progress">全程归一化进度（0～1）。</param>
    /// <param name="fromPosition">起点静止矩形左缘在轴上的坐标（例如标签的 X）。</param>
    /// <param name="fromLength">起点静止长度，必须为正。</param>
    /// <param name="toPosition">终点静止矩形左缘在轴上的坐标。</param>
    /// <param name="toLength">终点静止长度，必须为正。</param>
    public LeadingEdgeStretchSpan EvaluateSpan(
        double progress,
        double fromPosition,
        double fromLength,
        double toPosition,
        double toLength)
    {
        RequireFinite(progress, nameof(progress));
        RequireFinite(fromPosition, nameof(fromPosition));
        RequireFinite(toPosition, nameof(toPosition));
        RequirePositive(fromLength, nameof(fromLength));
        RequirePositive(toLength, nameof(toLength));

        // 基准长度的变化沿用前缘行程节奏：前缘到达终点时尺寸也恰好稳定下来。
        var travel = EvaluateTravel(progress);
        var restLength = fromLength + (toLength - fromLength) * travel;
        var fromCenter = fromPosition + fromLength * 0.5d;
        var toCenter = toPosition + toLength * 0.5d;
        var direction = toCenter < fromCenter ? -1d : 1d;
        // 运动前缘：向右滑动时是右缘，向左滑动时是左缘。原地仅改变宽度时按向右处理（右缘锚定、向左展开）。
        var fromLeading = direction > 0d ? fromPosition + fromLength : fromPosition;
        var toLeading = direction > 0d ? toPosition + toLength : toPosition;
        var distance = Math.Abs(toLeading - fromLeading);
        var referenceLength = Math.Min(fromLength, toLength);
        var stretch = MaximumStretch * EvaluateAmplitudeFactor(distance)
            * EvaluateStretchWeight(progress, distance, referenceLength);
        // 图形以中心为缩放原点、以当前基准长度参与布局：半长 = restLength * (1 + stretch) / 2。
        // 由前缘位置反推中心，使前缘严格停在行程指定的位置；多出的半长全部伸向运动反方向的后缘。
        var leading = fromLeading + (toLeading - fromLeading) * travel;
        var center = leading - direction * restLength * 0.5d * (1d + stretch);
        return new LeadingEdgeStretchSpan(center, 1d + stretch, restLength);
    }

    /// <summary>
    ///     按进度与行程计算与几何无关的标量采样（前缘行程比例、沿运动轴的相对伸长量）。
    ///     适用于任意方向的变换：中心 = 起点中心 + 位移 × <see cref="LeadingEdgeStretchSample.Travel" />
    ///     − 运动方向单位向量 × 轴向半尺寸 × <see cref="LeadingEdgeStretchSample.Stretch" />。
    /// </summary>
    /// <param name="progress">全程归一化进度（0～1）。</param>
    /// <param name="distance">起点到终点的直线距离（非负）。</param>
    /// <param name="extentAlongMotion">形状静止时沿运动方向的完整尺寸（例如竖条为高度 20px、横条为宽度），必须为正。</param>
    public LeadingEdgeStretchSample Sample(double progress, double distance, double extentAlongMotion)
    {
        RequireFinite(progress, nameof(progress));
        RequireFinite(distance, nameof(distance));
        RequirePositive(extentAlongMotion, nameof(extentAlongMotion));
        var travel = EvaluateTravel(progress);
        var stretch = MaximumStretch * EvaluateAmplitudeFactor(distance)
            * EvaluateStretchWeight(progress, distance, extentAlongMotion);
        return new LeadingEdgeStretchSample(travel, stretch);
    }

    /// <summary>
    ///     按行程计算拉伸/回收幅度的归一化系数（0～1）：与运动距离成正比线性增长，即 d / <see cref="MaximumAmplitudeDistance" />，
    ///     其中 240 只是 <see cref="MaximumAmplitudeDistance" /> 的默认值，自定义封顶行程时按实际配置值计算。
    ///     距离为 0 时系数为 0；在参考行程 36px 处默认系数为 0.15，乘上 <see cref="MaximumStretch" />
    ///     后恰好等于原实现的相邻项幅度；达到 <see cref="MaximumAmplitudeDistance" /> 后封顶为 1。
    /// </summary>
    public double EvaluateAmplitudeFactor(double distance)
    {
        RequireFinite(distance, nameof(distance));
        if (distance <= 0d)
            return 0d;
        if (distance >= MaximumAmplitudeDistance)
            return 1d;

        return distance / MaximumAmplitudeDistance;
    }

    /// <summary>
    ///     前缘行程进度：在 <see cref="TravelEndProgress" /> 之前沿 <see cref="TravelCurve" /> 从 0 走到 1，
    ///     之后保持为 1（停在目标位置，不越过终点）。
    /// </summary>
    public double EvaluateTravel(double progress)
    {
        RequireFinite(progress, nameof(progress));
        if (progress <= 0d)
            return 0d;
        if (progress >= TravelEndProgress)
            return 1d;

        return TravelCurve.Ease(progress / TravelEndProgress);
    }

    /// <summary>
    ///     拉伸权重（峰值归一化为 1），决定当前伸长量占峰值伸长量的比例；实际伸长量 = 最大伸长量 × 幅度系数 × 权重。
    ///     <para>起点到峰值：沿钟形上升段 q^rise · (1-q)^fall / 峰值；</para>
    ///     <para>峰值到前缘到站：沿钟形下降段，拉长开始缓缓释放；</para>
    ///     <para>前缘到站之后：改用 <see cref="EvaluateRecoveryWeight" /> 的回收曲线完成剩余释放。</para>
    /// </summary>
    /// <param name="progress">全程归一化进度（0～1）。</param>
    /// <param name="distance">起点到终点的直线距离（像素）。</param>
    /// <param name="extentAlongMotion">形状静止时沿运动方向的完整尺寸（像素）。</param>
    public double EvaluateStretchWeight(double progress, double distance, double extentAlongMotion)
    {
        RequirePositive(extentAlongMotion, nameof(extentAlongMotion));
        RequireFinite(progress, nameof(progress));
        RequireFinite(distance, nameof(distance));
        if (progress <= 0d || progress >= 1d)
            return 0d;

        if (progress <= TravelEndProgress)
        {
            return Math.Pow(progress, StretchRisePower) * Math.Pow(1d - progress, StretchFallPower)
                / _stretchPeakShape;
        }

        return StretchAtTravelEnd * EvaluateRecoveryWeight(progress, distance, extentAlongMotion);
    }

    /// <summary>
    ///     前缘到站后的伸长量回收比例（1 → 0）。令 s = (q − qArrival) / (1 − qArrival) 为回收段的归一化时间，
    ///     g(s) = w·(1−s)^p + (1−w)·(1−s)^n，其中 n = <see cref="SettlePower" />。
    ///     <para>
    ///         初段斜率与钟形曲线在到站处的收缩速度一致；指数 p 与权重 w 由
    ///         “伸长量在到站处二阶导数连续”解出：钟形曲线在前缘到站瞬间仍以逐渐减小的速度释放（后缘在减速），
    ///         新曲线必须以同样的曲率接续，而不是让减速度突然变浅、随后再变深。
    ///     </para>
    ///     <para>
    ///         这样后缘在整个回收过程中：速度为正值且单调递减到 0，加速度为负且单调趋向 0，
    ///         到站处加速度连续、终点处速度与加速度同时为零，因此既没有顿挫也没有长尾蠕动。
    ///     </para>
    /// </summary>
    /// <param name="progress">全程归一化进度（0～1）。</param>
    /// <param name="distance">起点到终点的直线距离（像素）。</param>
    /// <param name="extentAlongMotion">形状静止时沿运动方向的完整尺寸（像素）。</param>
    public double EvaluateRecoveryWeight(double progress, double distance, double extentAlongMotion)
    {
        RequirePositive(extentAlongMotion, nameof(extentAlongMotion));
        RequireFinite(progress, nameof(progress));
        RequireFinite(distance, nameof(distance));
        if (progress <= TravelEndProgress)
            return 1d;
        if (progress >= 1d)
            return 0d;

        var recoveryProgress = (progress - TravelEndProgress) / (1d - TravelEndProgress);
        var (highPower, highWeight) = ResolveRecoveryExponents(distance, extentAlongMotion);
        var inverse = 1d - recoveryProgress;

        return highWeight * Math.Pow(inverse, highPower)
            + (1d - highWeight) * Math.Pow(inverse, SettlePower);
    }

    /// <summary>
    ///     求给定行程距离下回收曲线的初段指数 p 与权重 w。
    ///     <para>
    ///         记 beta 为到站处的归一化收缩速度（−g'(0)），r 为到站处的归一化曲率（g''(0)）。
    ///         在凸组合 g(s)=w(1−s)^p+(1−w)(1−s)^q 下：
    ///         beta = w·p + (1−w)·q，r = w·p(p−1) + (1−w)·q(q−1)，
    ///         消去 w 得 p = (r − beta·(q−1)) / (beta − q)，w = (beta − q) / (p − q)。
    ///     </para>
    ///     <para>
    ///         r 由伸长量在前缘到站处的二阶导数（即后缘加速度）连续条件给出（a 为到站进度）：
    ///         到站前伸长量 E(q) = K·S(q)，S 为钟形权重，故 E''(a−) = K·S(a)·(S''/S)(a)；
    ///         到站后 E(q) = K·S(a)·g(s)，E''(a+) = K·S(a)·r / (1−a)²。
    ///         后缘位置 R(q) = d·T(q) − E(q)，到站前 R''(a−) = d·T''(a) − E''(a−)，
    ///         到站后 T 为常数，R''(a+) = −E''(a+)。令两者相等解得
    ///         r = (1−a)² · [ (S''/S)(a) − d·T''(a) / (K·S(a)) ]，即下方实现。
    ///         （T''(a) 为负，故 −d·T''(a) 为正，短程时该项主导，使后缘保持“持续减速”而不是先松后紧。）
    ///     </para>
    /// </summary>
    private (double HighPower, double HighWeight) ResolveRecoveryExponents(double distance, double extentAlongMotion)
    {
        var factor = EvaluateAmplitudeFactor(distance);
        if (factor <= 0d || distance <= 0d || MaximumStretch <= 0d)
            return (SettlePower, 0d);

        // 峰值伸长量与到站时剩余伸长量都换算回像素：形状沿运动轴尺寸 × 相对伸长量。
        var peakExtensionPixels = extentAlongMotion * MaximumStretch * factor;
        var gapAtArrival = peakExtensionPixels * StretchAtTravelEnd;
        var recoveryDuration = 1d - TravelEndProgress;
        var curvature = recoveryDuration * recoveryDuration
            * (_stretchBellCurvatureRatio
               - distance * _travelEndCurvature / gapAtArrival);
        // 到站处的归一化收缩速度 beta = −g'(0) = −(1−a)·(ln S)'(a)。
        var beta = recoveryDuration * -_stretchLogSlopeAtTravelEnd;
        var settle = SettlePower;
        var highPower = (curvature - beta * (settle - 1d)) / (beta - settle);
        var highWeight = (beta - settle) / (highPower - settle);

        // 数值保护：极端参数下若解出的组合不再是凸组合（权重越界或指数异常），
        // 退化为单条指数 beta 的回收曲线（beta 恒大于收尾幂时速度仍全程单调递减并二阶收尾）。
        if (!(highPower > settle) || !(highWeight > 0d) || !(highWeight <= 1d) || !double.IsFinite(highPower))
            return (beta, 1d);

        return (highPower, highWeight);
    }

    private static void RequireFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName, "参数必须是有限数值。");
    }

    private static void RequirePositive(double value, string parameterName)
    {
        RequireFinite(value, parameterName);
        if (value <= 0d)
            throw new ArgumentOutOfRangeException(parameterName, "参数必须是正数。");
    }
}
