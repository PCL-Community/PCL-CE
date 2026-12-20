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

        return EvaluateDisplacement(_damping, _angularFrequency, seconds);
    }

    protected override double EaseCore(double progress)
    {
        var zeta = _damping;
        var omega = _angularFrequency;
        var duration = _durationSeconds;
        var x = omega * duration;

        // 极短时长或极慢弹簧下，起止位移都趋于 0（甚至下溢），直接相除会得到 0/0 或溢出。
        // 此时位移可展开为 x²·S(ζ, x)，归一化后为 p²·S(ζ, px)/S(ζ, x)，与 x 的大小无关。
        if (double.IsFinite(x) && x < SeriesThreshold && Math.Abs(zeta * x) < SeriesThreshold)
        {
            var series = progress * progress * SeriesShape(zeta, x * progress) / SeriesShape(zeta, x);
            if (double.IsFinite(series))
                return series;
        }

        var total = EvaluateDisplacement(zeta, omega, duration);
        if (double.IsFinite(total) && total > 0d)
        {
            var normalized = EvaluateDisplacement(zeta, omega, progress * duration) / total;
            if (double.IsFinite(normalized))
                return normalized;
        }

        // 其余极端参数下起止位移已无法用有限精度区分（例如极大阻尼比在极短时间内），
        // 物理上已无可见回弹与延迟，退回单调有界的有限曲线，保证返回值永不为 NaN/∞。
        return zeta >= 1d ? progress : progress * progress;
    }

    /// <summary>位移小到可以用幂级数展开的阈值（无量纲时间 x = ωt 与阻尼时间 ζx）。</summary>
    private const double SeriesThreshold = 1e-2d;

    /// <summary>
    ///     小参数下未归一化位移 x²·S(ζ, x) 的级数部分。
    ///     由方程 S'' + 2ζS' + S = 0（S(0) = 1/2，S'(0) = −1/3）逐项求得，
    ///     对任意 ζ 都是一致收敛的多项式，不回弹区间内 S 恒为正。
    /// </summary>
    private static double SeriesShape(double zeta, double x)
    {
        var zx = zeta * x;
        var x2 = x * x;
        var zx2 = zx * zx;
        var zx4 = zx2 * zx2;
        return 0.5d - zx / 3d + (4d * zx2 - x2) / 24d
            + zx * (x2 - 2d * zx2) / 30d
            + (x2 * x2 / 720d - zx2 * x2 / 60d + zx4 / 45d)
            + zx * x2 * x2 * (-1d / 840d + 2d * zx2 / 315d - 2d * zx4 / 315d);
    }

    /// <summary>
    ///     计算弹簧在 <paramref name="seconds" /> 时刻的位移（0 → 1）。
    ///     各分支都改写成不会产生 ∞ − ∞、0·∞ 或 0/0 的稳定形式：
    ///     欠阻尼直接按衰减因子与振荡项计算；临界阻尼与过阻尼使用 <see cref="OneMinusExp" />，
    ///     在指数衰减极快时也只做有限量的减法。
    /// </summary>
    private static double EvaluateDisplacement(double zeta, double omega, double seconds)
    {
        if (seconds <= 0d)
            return 0d;

        var x = omega * seconds;
        if (double.IsInfinity(x))
            return 1d;

        // 起步阶段位移≈½(ωt)²，直接从级数求值可以避开 x² 下溢与指数相减的抵消。
        var zx = zeta * x;
        if (x < SeriesThreshold && Math.Abs(zx) < SeriesThreshold)
            return x * x * SeriesShape(zeta, x);

        if (zeta < 1d)
        {
            var decay = Math.Exp(-zx);
            if (decay == 0d)
                return 1d;
            var root = Math.Sqrt((1d - zeta) * (1d + zeta));
            var phase = x * root;
            if (!double.IsFinite(phase))
                return 1d;
            var value = 1d - decay * (Math.Cos(phase) + zeta * x / phase * Math.Sin(phase));
            return value is < 0d and > -1e-12d ? 0d : value;
        }

        if (zeta == 1d)
        {
            var decay = Math.Exp(-x);
            var value = 1d - decay * (1d + x);
            return value is < 0d and > -1e-12d ? 0d : value;
        }

        // 过阻尼：两个衰减指数都为正，位移是两个单调上升项之差：
        //   位移 = c₁(1 − e^(−a t)) − c₂(1 − e^(−b t))，
        //   其中 a = ω/(ζ+r) 为慢衰减率，b = ω(ζ+r) 为快衰减率，r = √(ζ²−1)，
        //   c₁ = ½(1+r)/r，c₂ = ½/(ζ²(1+r)r)。
        // 用 1 − e^(−x) 组合可避免大时间或极大阻尼下 e^(−ζωt) 下溢成 0 后出现 ∞ − ∞ 或 0·∞。
        // ζx = ζωt 很小（例如 ζ → ∞ 时 r 与 ζ 相消、起步位移极小）时改用不抵消的 cosh/sinh 形式。
        if (zx <= 1d)
        {
            var invZeta = 1d / zeta;
            var r0 = Math.Sqrt((1d - invZeta) * (1d + invZeta));
            var u = x * zeta * r0;
            var decay = Math.Exp(-zx);
            if (decay == 0d)
                return 1d;
            var sinhOverU = u < 1e-4d ? 1d + u * u * (1d / 6d + u * u / 120d) : Math.Sinh(u) / u;
            var value = 1d - decay * (Math.Cosh(u) + zx * sinhOverU);
            return value is < 0d and > -1e-12d ? 0d : value;
        }

        var inv = 1d / zeta;
        var r = Math.Sqrt((1d - inv) * (1d + inv));
        var c1 = 0.5d * (1d + r) / r;
        var c2 = 0.5d * inv * inv / ((1d + r) * r);
        var slowRate = omega * inv / (1d + r);
        var fastRate = omega * zeta * (1d + r);
        var slow = OneMinusExp(slowRate * seconds);
        var fast = OneMinusExp(fastRate * seconds);
        var over = c1 * slow - c2 * fast;
        return over is < 0d and > -1e-12d ? 0d : over;
    }

    /// <summary>稳定计算 1 − e^(−x)：x 很小时用泰勒展开避免相减抵消，x 很大时直接饱和为 1。</summary>
    private static double OneMinusExp(double x)
    {
        if (x >= 745d)
            return 1d;
        if (x < 1e-5d)
            return x * (1d - x * (0.5d - x / 6d));
        return 1d - Math.Exp(-x);
    }
}
