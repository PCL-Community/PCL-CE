using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation.Easings;
using PCL.Core.UI.Animation.Motion;

namespace PCL.Core.Test.Animation.Motion;

[TestClass]
public sealed class LeadingEdgeStretchMotionTest
{
    private const double IndicatorHeight = 20d;
    private static readonly LeadingEdgeStretchMotion Motion = LeadingEdgeStretchMotion.Default;

    [TestMethod]
    public void DefaultProfileKeepsLegacySidebarTuningAndAdjacentAmplitude()
    {
        // 剖面本身只描述进度（0～1）；侧栏 460ms 的时间轴由启动器适配层映射。
        Assert.AreEqual(0.45d, Motion.TravelEndProgress, 1e-12d);
        Assert.AreEqual(0.25d, Motion.StretchPeakProgress, 1e-12d);
        Assert.AreEqual(36d, Motion.MinimumAmplitudeDistance, 1e-12d);
        Assert.AreEqual(14d / 135d, Motion.MinimumDistanceStretch, 1e-12d);
        Assert.AreEqual(240d, Motion.MaximumAmplitudeDistance, 1e-12d);
        Assert.AreEqual(0.25d, Motion.TravelCurve.X1, 1e-12d);
        Assert.AreEqual(0.70d, Motion.TravelCurve.Y1, 1e-12d);
        Assert.AreEqual(0.30d, Motion.TravelCurve.X2, 1e-12d);
        Assert.AreEqual(1.00d, Motion.TravelCurve.Y2, 1e-12d);

        // 相邻两项（36px）的幅度与改动前完全一致：0.40 × smoothstep(36 / 108) = 14/135。
        var t = 36d / 108d;
        var legacyStretch = 0.40d * t * t * (3d - 2d * t);
        Assert.AreEqual(14d / 135d, Motion.MinimumDistanceStretch, 1e-12d);
        Assert.AreEqual(legacyStretch, Motion.MinimumDistanceStretch, 1e-12d);
        var adjacent = Motion.Sample(Motion.StretchPeakProgress, 36d, IndicatorHeight);
        Assert.AreEqual(1d + 14d / 135d, adjacent.ScaleAlongMotion, 1e-12d);
        Assert.AreEqual(20d * 14d / 135d, IndicatorHeight * adjacent.Stretch, 1e-12d);
        Assert.AreEqual(2.074d, IndicatorHeight * adjacent.Stretch, 0.001d);

        // 默认页面运动曲线确实就是 (0.25, 0.70, 0.30, 1.00) 的贝塞尔。
        var ease = new CubicBezierEasing(0.25d, 0.70d, 0.30d, 1.00d);
        foreach (var progress in new[] { 0.1d, 0.25d, 0.5d, 0.8d, 1d })
            Assert.AreEqual(ease.Ease(progress), Motion.EvaluateTravel(progress * 0.45d), 1e-12d);
    }

    [TestMethod]
    public void TravelCurveOnlyDeceleratesAndDocksExactly()
    {
        Assert.AreEqual(0d, Motion.EvaluateTravel(0d), 1e-12d);
        Assert.AreEqual(0d, Motion.EvaluateTravel(-0.5d), 1e-12d);
        Assert.AreEqual(1d, Motion.EvaluateTravel(0.45d), 1e-12d);
        Assert.AreEqual(1d, Motion.EvaluateTravel(0.6d), 1e-12d);
        Assert.AreEqual(1d, Motion.EvaluateTravel(1d), 1e-12d);
        // 缓出（从快到慢）：第一段走得比第二段多，越到后面每段增量越小。
        var firstQuarter = Motion.TravelCurve.Ease(0.25d);
        var secondQuarter = Motion.TravelCurve.Ease(0.5d) - firstQuarter;
        var thirdQuarter = Motion.TravelCurve.Ease(0.75d) - Motion.TravelCurve.Ease(0.5d);
        var fourthQuarter = 1d - Motion.TravelCurve.Ease(0.75d);
        Assert.IsTrue(firstQuarter > secondQuarter && secondQuarter > thirdQuarter && thirdQuarter > fourthQuarter,
            $"行程曲线应全程减速：{firstQuarter:0.000} / {secondQuarter:0.000} / {thirdQuarter:0.000} / {fourthQuarter:0.000}");
        Assert.IsTrue(firstQuarter > 0.5d, $"前四分之一时间应走过一半以上路程：{firstQuarter:0.000}");

        var previous = 0d;
        for (var i = 1; i <= 1000; i++)
        {
            var value = Motion.EvaluateTravel(i / 1000d);
            Assert.IsTrue(value >= previous - 1e-12d, $"前缘不应回退：进度 {i / 1000d:0.000}");
            Assert.IsTrue(value <= 1d + 1e-12d, "前缘不应越过终点");
            previous = value;
        }
        Assert.AreEqual(1d, previous, 1e-12d);
    }

    [TestMethod]
    public void AmplitudeGrowsLinearlyWithDistanceAndCapsAtMaximum()
    {
        Assert.AreEqual(1d, Motion.EvaluateAmplitudeFactor(240d), 1e-12d);
        Assert.AreEqual(1d, Motion.EvaluateAmplitudeFactor(500d), 1e-12d);
        Assert.AreEqual(0d, Motion.EvaluateAmplitudeFactor(0d), 1e-12d);
        Assert.AreEqual(0d, Motion.EvaluateAmplitudeFactor(-10d), 1e-12d);
        foreach (var (distance, expected) in new[]
                 {
                     (18d, 0.075d), (36d, 0.15d), (54d, 0.225d), (72d, 0.30d), (90d, 0.375d),
                     (108d, 0.45d), (144d, 0.60d), (180d, 0.75d), (216d, 0.90d), (240d, 1d)
                 })
            Assert.AreEqual(expected, Motion.EvaluateAmplitudeFactor(distance), 1e-12d, $"距离 {distance}px 的幅度系数应与行程成正比");

        // 峰值伸长量：每多走 72px 就多伸长一个相邻项（2.074px），240px 封顶为 13.83px。
        var adjacentPeak = IndicatorHeight * Motion.MaximumStretch * Motion.EvaluateAmplitudeFactor(36d);
        var previous = 0d;
        foreach (var distance in new[] { 18d, 36d, 54d, 72d, 108d, 144d, 180d, 216d, 240d, 360d })
        {
            var pose = Motion.EvaluatePose(Motion.StretchPeakProgress, 0d, distance, IndicatorHeight * 0.5d);
            var peakExtension = IndicatorHeight * (pose.ScaleAlongMotion - 1d);
            Assert.AreEqual(IndicatorHeight * Motion.MaximumStretch * Motion.EvaluateAmplitudeFactor(distance), peakExtension, 1e-9d);
            Assert.IsTrue(peakExtension >= previous - 1e-12d, $"伸长峰值应随行程不减：d={distance}");
            if (distance < Motion.MaximumAmplitudeDistance)
                Assert.IsTrue(peakExtension > previous + 1e-9d, $"伸长峰值应随行程严格增大：d={distance}");
            else if (distance > Motion.MaximumAmplitudeDistance)
                Assert.AreEqual(previous, peakExtension, 1e-12d, "超过满幅度距离后应封顶");
            previous = peakExtension;
        }
        Assert.AreEqual(2.074d, adjacentPeak, 0.001d);
        Assert.AreEqual(13.827d, previous, 0.002d);

        // 到站时的剩余伸长量（后缘尚欠的回收量）同比例随行程增大。
        var previousGap = 0d;
        foreach (var distance in new[] { 18d, 36d, 72d, 108d, 144d, 240d, 360d })
        {
            var pose = Motion.EvaluatePose(Motion.TravelEndProgress, 0d, distance, IndicatorHeight * 0.5d);
            var gap = IndicatorHeight * (pose.ScaleAlongMotion - 1d);
            Assert.IsTrue(gap > previousGap + 1e-9d || (distance > 240d && Math.Abs(gap - previousGap) < 1e-9d), $"到站余量应随行程增大：d={distance}");
            previousGap = gap;
        }
        Assert.AreEqual(1.045d, IndicatorHeight * 14d / 135d * Motion.StretchAtTravelEnd, 0.002d);
        Assert.AreEqual(6.968d, previousGap, 0.01d);
    }

    [TestMethod]
    public void ScaleAwayFromMotionAxisIsNotPartOfTheScalarModel()
    {
        // 标量模型只给出沿运动方向的缩放比例与行程比例：任意方向都只是同一组数。
        foreach (var progress in new[] { 0d, 0.1d, 0.25d, 0.45d, 0.7d, 1d })
        {
            var sample = Motion.Sample(progress, 108d, IndicatorHeight);
            Assert.AreEqual(Motion.EvaluateTravel(progress), sample.Travel, 1e-12d);
            Assert.AreEqual(1d + sample.Stretch, sample.ScaleAlongMotion, 1e-12d);
            Assert.IsTrue(sample.ScaleAlongMotion >= 1d - 1e-12d, "沿运动方向只拉伸不收缩");
            Assert.IsTrue(sample.ScaleAlongMotion <= 1d + 0.6914d + 1e-9d, "拉伸不超过封顶幅度");
        }
        Assert.AreEqual(new LeadingEdgeStretchSample(0d, 0d), Motion.Sample(0d, 108d, IndicatorHeight));
        var final = Motion.Sample(1d, 108d, IndicatorHeight);
        Assert.AreEqual(1d, final.Travel, 1e-12d);
        Assert.AreEqual(0d, final.Stretch, 1e-12d);
    }

    [TestMethod]
    public void PosesAreMirroredForOppositeDirectionsAndZeroForIdle()
    {
        foreach (var progress in new[] { 0d, 0.05d, 0.1d, 0.25d, 0.45d, 0.6d, 0.85d, 1d })
        {
            var forward = Motion.EvaluatePose(progress, 0d, 72d, IndicatorHeight * 0.5d);
            var backward = Motion.EvaluatePose(progress, 72d, 0d, IndicatorHeight * 0.5d);
            Assert.AreEqual(forward.ScaleAlongMotion, backward.ScaleAlongMotion, 1e-12d, "上下方向缩放应一致");
            // 反向运动是正向运动的严格镜像：起始 72 + 反向中心位置 = 正向中心位置。
            Assert.AreEqual(72d - forward.Center, backward.Center, 1e-9d, "相反方向应严格镜像");
            // 任意起点平移等价：只与位移差有关。
            var shifted = Motion.EvaluatePose(progress, 36d, 108d, IndicatorHeight * 0.5d);
            Assert.AreEqual(forward.Center + 36d, shifted.Center, 1e-9d);
        }
        var idle = Motion.EvaluatePose(0.4d, 12d, 12d, IndicatorHeight * 0.5d);
        Assert.AreEqual(12d, idle.Center, 1e-12d);
        Assert.AreEqual(1d, idle.ScaleAlongMotion, 1e-12d);
        Assert.AreEqual(1d, Motion.Sample(0.4d, 0d, IndicatorHeight).ScaleAlongMotion, 1e-12d);
    }

    [TestMethod]
    public void LeadingEdgeFollowsTravelCurveExactlyAndNeverOvershoots()
    {
        foreach (var distance in new[] { 18d, 36d, 54d, 72d, 108d, 144d, 240d, 360d })
        {
            var half = IndicatorHeight * 0.5d;
            var previousLeading = 0d;
            var previousTrailing = 0d;
            const int steps = 920;
            for (var i = 0; i <= steps; i++)
            {
                var progress = (double)i / steps;
                var pose = Motion.EvaluatePose(progress, 0d, distance, half);
                var stretch = half * (pose.ScaleAlongMotion - 1d);
                var leading = pose.Center + stretch; // 向下运动时下边缘是前缘
                var trailing = pose.Center - stretch; // 上边缘是后缘
                Assert.IsTrue(stretch >= -1e-12d, "沿运动方向不得反向收缩");
                Assert.AreEqual(distance * Motion.EvaluateTravel(progress), leading, 1e-9d, $"前缘必须严格等于纯行程：d={distance}，p={progress:0.000}");
                Assert.IsTrue(leading >= -1e-9d && leading <= distance + 1e-9d, $"前缘不得越界：d={distance}");
                Assert.IsTrue(trailing >= -1e-9d && trailing <= distance + 1e-9d, $"后缘不得越界：d={distance}");
                if (i > 0)
                {
                    Assert.IsTrue(leading >= previousLeading - 1e-9d, $"前缘不得回弹：d={distance}，p={progress:0.000}");
                    Assert.IsTrue(trailing >= previousTrailing - 1e-9d, $"后缘不得回弹：d={distance}，p={progress:0.000}");
                }
                previousLeading = leading;
                previousTrailing = trailing;
            }
            Assert.AreEqual(distance, previousLeading, 1e-9d, "终点前缘精确停靠");
            Assert.AreEqual(distance, previousTrailing, 1e-9d, "终点后缘精确追平");
            var endPose = Motion.EvaluatePose(1d, 0d, distance, half);
            Assert.AreEqual(distance, endPose.Center, 1e-9d);
            Assert.AreEqual(1d, endPose.ScaleAlongMotion, 1e-9d);
        }
    }

    [TestMethod]
    public void LeadingEdgeDocksBeforeTotalDurationEnds()
    {
        foreach (var distance in new[] { 36d, 108d, 240d })
        {
            var arrival = Motion.TravelEndProgress;
            var atArrival = Motion.EvaluatePose(arrival, 0d, distance, IndicatorHeight * 0.5d);
            var half = IndicatorHeight * 0.5d;
            Assert.AreEqual(distance, atArrival.Center + half * (atArrival.ScaleAlongMotion - 1d), 1e-9d, "到站瞬间前缘已到终点");
            Assert.IsTrue(atArrival.ScaleAlongMotion > 1d, "到站时应仍在回收");
            for (var i = 1; i <= 100; i++)
            {
                var progress = arrival + (1d - arrival) * i / 100d;
                var pose = Motion.EvaluatePose(progress, 0d, distance, half);
                Assert.AreEqual(distance, pose.Center + half * (pose.ScaleAlongMotion - 1d), 1e-9d, "到站后前缘不再移动");
            }
        }
    }

    [TestMethod]
    public void TrailingEdgeRecoveryIsContinuousDeceleratingAndCastsAThinTail()
    {
        // 相邻两项 36px：直接按模型求值（不再依赖侧栏控件类）。
        const double durationSeconds = 0.46d;
        var arrival = Motion.TravelEndProgress;
        static double Location(double progress, double distance)
        {
            var pose = Motion.EvaluatePose(progress, 0d, distance, IndicatorHeight * 0.5d);
            return pose.Center - IndicatorHeight * 0.5d * (pose.ScaleAlongMotion - 1d);
        }

        foreach (var distance in new[] { 18d, 36d, 54d, 72d, 108d, 144d, 240d, 360d })
        {
            const double h = 1e-5d;
            var velocityBefore = (Location(arrival, distance) - Location(arrival - h, distance)) / (h * durationSeconds);
            var velocityAfter = (Location(arrival + h, distance) - Location(arrival, distance)) / (h * durationSeconds);
            var accelerationBefore = (Location(arrival, distance) - 2d * Location(arrival - h, distance) + Location(arrival - 2d * h, distance)) / (h * h * durationSeconds * durationSeconds);
            var accelerationAfter = (Location(arrival + 2d * h, distance) - 2d * Location(arrival + h, distance) + Location(arrival, distance)) / (h * h * durationSeconds * durationSeconds);
            Assert.IsTrue(velocityBefore > 0d, $"d={distance} 到站时后缘仍在靠近");
            Assert.AreEqual(velocityBefore, velocityAfter, Math.Max(0.05d, velocityBefore * 0.002d), $"d={distance} 后缘速度在到站处应连续");
            Assert.AreEqual(accelerationBefore, accelerationAfter, Math.Max(0.5d, Math.Abs(accelerationBefore) * 0.004d), $"d={distance} 后缘加速度在到站处应连续");

            var previousSpeed = double.PositiveInfinity;
            var previousDeceleration = double.PositiveInfinity;
            const int samples = 180;
            for (var i = 0; i < samples; i++)
            {
                var progress = arrival + (1d - arrival) * i / samples;
                var speed = (Location(progress + h, distance) - Location(progress - h, distance)) / (2d * h * durationSeconds);
                Assert.IsTrue(speed > 0d && speed < previousSpeed + 1e-9d, $"d={distance} 后缘速度应为正且单调递减：进度 {progress:0.000}");
                previousSpeed = speed;
                var acceleration = (Location(progress + h, distance) - 2d * Location(progress, distance) + Location(progress - h, distance)) / (h * h * durationSeconds * durationSeconds);
                if (speed > 0.05d)
                {
                    var deceleration = -acceleration;
                    Assert.IsTrue(deceleration > -1e-3d, $"d={distance} 回收时不应重新加速");
                    Assert.IsTrue(deceleration <= previousDeceleration + Math.Max(0.02d, previousDeceleration * 0.015d), $"d={distance} 减速度应单调变浅");
                    previousDeceleration = deceleration;
                }
            }
        }

        // 60Hz 逐帧收尾：后缘每帧严格向前且步长递减，不蠕动。
        const double frameMilliseconds = 1000d / 60d;
        foreach (var distance in new[] { 18d, 36d, 72d, 108d, 144d, 240d })
        {
            var previousTrailing = Location(0d, distance);
            var previousStep = double.PositiveInfinity;
            var steps = new System.Collections.Generic.List<double>();
            for (var frame = 1; frame * frameMilliseconds <= 460d + 0.01d; frame++)
            {
                var progress = Math.Min(1d, frame * frameMilliseconds / 460d);
                var trailing = Location(progress, distance);
                var step = trailing - previousTrailing;
                Assert.IsTrue(step >= -1e-12d, $"d={distance} 帧 {frame} 后缘不得后退");
                if (frame > 460d * arrival / frameMilliseconds + 1d)
                {
                    Assert.IsTrue(step > 0d && step < previousStep + 1e-12d, $"d={distance} 帧 {frame} 回收步长应严格递减");
                    steps.Add(step);
                }
                previousStep = step;
                previousTrailing = trailing;
            }
            var finalStep = distance - previousTrailing;
            Assert.IsTrue(finalStep >= 0d && finalStep < previousStep + 1e-12d, $"d={distance} 最后一帧应继续减速落位");
            steps.Add(finalStep);
            var tail = steps.TakeLast(3).Sum();
            var tailScale = Math.Min(distance / Motion.MinimumAmplitudeDistance, Motion.MaximumAmplitudeDistance / Motion.MinimumAmplitudeDistance);
            Assert.IsTrue(tail < 0.02d * tailScale, $"d={distance} 收尾拖尾过长：{tail:0.0000}px");
            Assert.IsTrue(steps[steps.Count / 2] > 0.01d, $"d={distance} 回收中段仍有连续可见移动");
        }
    }

    [TestMethod]
    public void CustomSpeedProfileScalesStretchWithoutChangingCurveShape()
    {
        // 速度剖面：同样是 (p, p, p, 1) 类的凸缓动，行程曲线的终点曲率由构造函数解析计算，回收仍能保持连续。
        var smoother = new CubicBezierEasing(0.30d, 0.00d, 0.30d, 1.00d);
        var motion = new LeadingEdgeStretchMotion(smoother);
        Assert.AreSame(smoother, motion.TravelCurve);
        Assert.AreEqual(smoother.Ease(0.2d), motion.EvaluateTravel(0.2d * 0.45d), 1e-12d);
        Assert.AreEqual(14d / 135d, motion.MinimumDistanceStretch, 1e-12d);

        const double h = 1e-5d;
        var arrival = motion.TravelEndProgress;
        static double Location(LeadingEdgeStretchMotion m, double progress, double distance)
        {
            var pose = m.EvaluatePose(progress, 0d, distance, IndicatorHeight * 0.5d);
            return pose.Center - IndicatorHeight * 0.5d * (pose.ScaleAlongMotion - 1d);
        }
        var before = (Location(motion, arrival, 36d) - 2d * Location(motion, arrival - h, 36d) + Location(motion, arrival - 2d * h, 36d)) / (h * h * 0.46d * 0.46d);
        var after = (Location(motion, arrival + 2d * h, 36d) - 2d * Location(motion, arrival + h, 36d) + Location(motion, arrival, 36d)) / (h * h * 0.46d * 0.46d);
        Assert.AreEqual(before, after, Math.Max(0.5d, Math.Abs(before) * 0.005d), "自定义行程曲线下后缘加速度仍应连续");
        // 行程曲线必须是终点处斜率为 0 的不越界缓动。
        Assert.AreEqual(1d, smoother.Ease(1d), 1e-12d);
    }

    [TestMethod]
    public void InvalidProfileParametersAreRejected()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), travelEndProgress: 0d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), travelEndProgress: 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 1.4d, 0.3d, 1d)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 1.0d, 1d)), "x2 = 1 时终点曲率发散");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), minimumAmplitudeDistance: 0d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), minimumDistanceStretch: -1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), maximumAmplitudeDistance: 10d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), settlePower: 2d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), settlePower: 4d)); // 收尾幂必须小于到站处的归一化收缩速度（默认约 3.56）
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), stretchRisePower: 3d, stretchFallPower: 2d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LeadingEdgeStretchMotion(new CubicBezierEasing(0.25d, 0.7d, 0.3d, 1d), travelEndProgress: 0.2d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Motion.EvaluatePose(0.5d, 0d, 10d, 0d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Motion.EvaluatePose(0.5d, 0d, 10d, -1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Motion.EvaluatePose(0.5d, 0d, 10d, double.NaN));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Motion.Sample(0.5d, 10d, 0d));
    }
}
