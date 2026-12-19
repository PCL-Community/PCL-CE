namespace PCL.Core.UI.Animation.Easings;

/// <summary>
///     三次贝塞尔缓动：以 (0, 0)、(x1, y1)、(x2, y2)、(1, 1) 为控制点，按时间进度求取缓动值。
///     x1、x2 须位于 [0, 1]，以保证进度曲线在时间轴上单调，可唯一反解参数。
/// </summary>
public sealed class CubicBezierEasing : Easing
{
    private const double DerivativeEpsilon = 1e-12d;

    private readonly double _x1;
    private readonly double _x2;
    private readonly double _y1;
    private readonly double _y2;

    public CubicBezierEasing(double x1, double y1, double x2, double y2)
    {
        if (!double.IsFinite(x1) || x1 is < 0d or > 1d)
            throw new ArgumentOutOfRangeException(nameof(x1));
        if (!double.IsFinite(y1))
            throw new ArgumentOutOfRangeException(nameof(y1));
        if (!double.IsFinite(x2) || x2 is < 0d or > 1d)
            throw new ArgumentOutOfRangeException(nameof(x2));
        if (!double.IsFinite(y2))
            throw new ArgumentOutOfRangeException(nameof(y2));

        _x1 = x1;
        _y1 = y1;
        _x2 = x2;
        _y2 = y2;
    }

    /// <summary>时间轴控制点 X 坐标。</summary>
    public double X1 => _x1;

    /// <summary>缓动值控制点 Y 坐标。</summary>
    public double Y1 => _y1;

    /// <summary>时间轴控制点 X 坐标。</summary>
    public double X2 => _x2;

    /// <summary>缓动值控制点 Y 坐标。</summary>
    public double Y2 => _y2;

    protected override double EaseCore(double progress)
    {
        // Easing 基类已处理 <= 0 与 >= 1 的端点，这里只需反解 (0, 1) 内的进度。
        var parameter = SolveParameter(progress);
        return Sample(parameter, _y1, _y2);
    }

    /// <summary>由时间进度反解贝塞尔参数：先用牛顿迭代，偏离区间时退回二分。</summary>
    private double SolveParameter(double progress)
    {
        var lower = 0d;
        var upper = 1d;
        var parameter = progress;

        for (var i = 0; i < 8; i++)
        {
            var difference = Sample(parameter, _x1, _x2) - progress;
            if (Math.Abs(difference) < 1e-10d)
                return parameter;

            if (difference < 0d)
                lower = parameter;
            else
                upper = parameter;

            var derivative = SampleDerivative(parameter, _x1, _x2);
            if (derivative > DerivativeEpsilon)
            {
                var next = parameter - difference / derivative;
                if (next > lower && next < upper)
                {
                    parameter = next;
                    continue;
                }
            }

            parameter = (lower + upper) * 0.5d;
        }

        for (var i = 0; i < 32; i++)
        {
            parameter = (lower + upper) * 0.5d;
            if (Sample(parameter, _x1, _x2) < progress)
                lower = parameter;
            else
                upper = parameter;
        }

        return (lower + upper) * 0.5d;
    }

    private static double Sample(double parameter, double first, double second)
    {
        var inverse = 1d - parameter;
        return 3d * inverse * inverse * parameter * first
            + 3d * inverse * parameter * parameter * second
            + parameter * parameter * parameter;
    }

    private static double SampleDerivative(double parameter, double first, double second)
    {
        var inverse = 1d - parameter;
        return 3d * inverse * inverse * first
            + 6d * inverse * parameter * (second - first)
            + 3d * parameter * parameter * (1d - second);
    }
}