namespace PCL.Core.UI.Animation.Easings;

public sealed class CubicBezierEasing : Avalonia.Animation.Easings.Easing, IEasing
{
    private readonly double _x1;
    private readonly double _y1;
    private readonly double _x2;
    private readonly double _y2;

    public CubicBezierEasing(double x1, double y1, double x2, double y2)
    {
        if (!double.IsFinite(x1) || x1 is < 0d or > 1d)
            throw new ArgumentOutOfRangeException(nameof(x1));
        if (!double.IsFinite(x2) || x2 is < 0d or > 1d)
            throw new ArgumentOutOfRangeException(nameof(x2));
        if (!double.IsFinite(y1))
            throw new ArgumentOutOfRangeException(nameof(y1));
        if (!double.IsFinite(y2))
            throw new ArgumentOutOfRangeException(nameof(y2));

        _x1 = x1;
        _y1 = y1;
        _x2 = x2;
        _y2 = y2;
    }

    public override double Ease(double progress)
    {
        var value = Math.Clamp(progress, 0d, 1d);
        if (value <= 0d)
            return 0d;
        if (value >= 1d)
            return 1d;

        var lower = 0d;
        var upper = 1d;
        for (var i = 0; i < 16; i++)
        {
            var parameter = (lower + upper) * 0.5d;
            if (Bezier(parameter, _x1, _x2) < value)
                lower = parameter;
            else
                upper = parameter;
        }

        return Bezier((lower + upper) * 0.5d, _y1, _y2);
    }

    public double Ease(int currentFrame, int totalFrames)
    {
        return totalFrames <= 1 ? 1d : Ease((double)currentFrame / (totalFrames - 1));
    }

    private static double Bezier(double parameter, double first, double second)
    {
        var inverse = 1d - parameter;
        return 3d * inverse * inverse * parameter * first
            + 3d * inverse * parameter * parameter * second
            + parameter * parameter * parameter;
    }
}

public static class CubicBezierEasings
{
    public static CubicBezierEasing SelectionIndicator { get; } = new(0.4d, 0d, 0.2d, 1d);
}
