namespace PCL.Core.UI.Animation.Easings;

/// <summary>
///     带回弹的弹簧缓出曲线：把阻尼弹簧的位移响应按终点值归一化，
///     适合下拉展开等需要快速到位、末尾带一点回弹的尺寸/位移过渡。
///     <para>
///         物理模型：x(t) = 1 − e^(−ζωt) · (cos(ω_d t) + (ζω / ω_d) · sin(ω_d t))，ω_d = ω√(1−ζ²)。
///         ζ &lt; 1 为欠阻尼：位移会先越过终点、达到一个较小的峰值，再在终点附近轻微回落并停稳；
///         ζ = 1 为临界阻尼，ζ &gt; 1 为真正的过阻尼（指数形式展开计算），后两者单调逼近终点、不回弹。
///     </para>
///     <para>
///         之所以不用 Avalonia 自带的 <c>SpringEasing</c>：它的无参构造物理量全为 0，所有进度返回 NaN；
///         其求解器在阻尼比 ≥ 1 时一律按临界阻尼计算，且返回的是未归一化的物理响应，进度 1 处并不精确为 1。
///         本类直接按物理公式计算并按终点归一化，进度 0 精确返回 0、进度 1 精确返回 1，
///         参数非法时立即抛出，不把 NaN 带进界面。
///     </para>
///     <para>
///         进度与物理时间按 <see cref="Duration" /> 线性对应，因此可以直接替换任意
///         <c>FromToAnimationBase</c> 子类的缓动，并继续享受动画服务的速度倍率与瞬时模式处理。
///     </para>
/// </summary>
public sealed class SmoothSpringEasing : Easing
{
    /// <summary>默认阻尼比：0.69 的轻欠阻尼，行程过半时越过终点约 5.1%，再平滑回落到终点形成一点克制的回弹。</summary>
    public const double DefaultDamping = 0.69d;

    /// <summary>默认固有角频率（弧度/秒），与默认阻尼、默认时长配合，峰值出现在约 56% 进度处。</summary>
    public const double DefaultAngularFrequency = 30d;

    /// <summary>默认物理时长（秒）：约 107ms 越过自然高度、约 145ms 到达回弹峰值（超出约 5.1%），260ms 平滑收回停稳。</summary>
    public const double DefaultDurationSeconds = 0.26d;

    /// <summary>
    ///     默认曲线在归一化区间内的最大过冲比例（峰值约为终点的 1.051 倍），
    ///     供需要为回弹预留空间或尺寸上限的调用方使用。
    /// </summary>
    public const double DefaultOvershootFactor = 1.08d;

    private readonly double _damping;
    private readonly double _angularFrequency;
    private readonly double _durationSeconds;

    /// <summary>创建弹簧缓动。</summary>
    /// <param name="damping">阻尼比，必须为正；小于 1 会产生回弹，等于 1 为临界阻尼，大于 1 为过阻尼（越慢越平缓）。</param>
    /// <param name="angularFrequency">固有角频率（弧度/秒），必须为正；越大越快到达终点。</param>
    /// <param name="durationSeconds">曲线对应的物理时长（秒），必须为正；进度 1 时弹簧恰好走过该时长。</param>
    public SmoothSpringEasing(
        double damping = DefaultDamping,
        double angularFrequency = DefaultAngularFrequency,
        double durationSeconds = DefaultDurationSeconds)
    {
        if (!double.IsFinite(damping) || damping <= 0d)
            throw new ArgumentOutOfRangeException(nameof(damping), "阻尼比必须是正的有限值。");
        if (!double.IsFinite(angularFrequency) || angularFrequency <= 0d)
            throw new ArgumentOutOfRangeException(nameof(angularFrequency), "固有角频率必须是正的有限值。");
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0d)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), "物理时长必须是正的有限值。");

        _damping = damping;
        _angularFrequency = angularFrequency;
        _durationSeconds = durationSeconds;
    }

    /// <summary>阻尼比。</summary>
    public double Damping => _damping;

    /// <summary>固有角频率（弧度/秒）。</summary>
    public double AngularFrequency => _angularFrequency;

    /// <summary>曲线对应的物理时长（秒）。</summary>
    public double DurationSeconds => _durationSeconds;

    /// <summary>该组参数是否会在终点附近产生回弹（欠阻尼）。</summary>
    public bool Overshoots => _damping < 1d;

    /// <summary>
    ///     按物理时间 t 直接求未归一化的弹簧位移（t = 0 为 0，t → ∞ 为 1），便于调用方按真实秒数采样或调参。
    /// </summary>
    /// <param name="seconds">自运动开始起的物理时间（秒），必须为非负有限值且不超过 <see cref="DurationSeconds" />。</param>
    public double EvaluateAt(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0d || seconds > _durationSeconds)
            throw new ArgumentOutOfRangeException(nameof(seconds), "采样时间必须是 [0, DurationSeconds] 内的有限值。");

        var omega = _angularFrequency;
        var zeta = _damping;
        var decay = Math.Exp(-zeta * omega * seconds);

        if (zeta < 1d)
        {
            // 欠阻尼：余弦振荡叠加正弦项，sin(ω_d t)/ω_d 在 ω_d → 0 时极限为 t，不会出现 0/0。
            var dampedFrequency = omega * Math.Sqrt(1d - zeta * zeta);
            return 1d - decay * (Math.Cos(dampedFrequency * seconds)
                + zeta * omega / dampedFrequency * Math.Sin(dampedFrequency * seconds));
        }

        // ζ = 1：ω_d = 0，直接化简，避免 0/0。
        if (zeta == 1d)
            return 1d - decay * (1d + omega * seconds);

        // 过阻尼：用指数形式展开，避免大时间下 cosh/sinh 溢出而 e^(−ζωt) 下溢成 0·∞。
        var overFrequency = omega * Math.Sqrt(zeta * zeta - 1d);
        var ratio = zeta * omega / overFrequency;
        var fastDecay = Math.Exp(-(zeta * omega - overFrequency) * seconds);
        var slowDecay = Math.Exp(-(zeta * omega + overFrequency) * seconds);
        return 1d - 0.5d * ((1d + ratio) * fastDecay + (1d - ratio) * slowDecay);
    }

    protected override double EaseCore(double progress)
    {
        var total = EvaluateAt(_durationSeconds);
        return EvaluateAt(progress * _durationSeconds) / total;
    }
}
