using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation.Motion;
using PCL.Core.UI.Animation;
using PCL.UI.Animation;

namespace PCL.Test.Animation;

[TestClass]
public sealed class LeadingEdgeStretchRetargetTest
{
    /// <summary>
    ///     在真实 Avalonia 布局与变换组上验证交接时的可见位姿读取：
    ///     源项高度 42、目标项高度 60、间距 2，源指示条正在拉伸并向下滑动（中心偏移 +7px、纵向缩放 1.125）。
    ///     映射到目标项局部坐标后，源可见中心应为 -16、可见长度应为 20 × 1.125 = 22.5。
    /// </summary>
    [TestMethod]
    public void CaptureIncludesSourceScaleTranslateAndDifferentItemHeights()
    {
        var scene = ArrangeScene(out var source, out var target, out var sourceCheck, out var targetPan, out var targetCheck);

        var (translate, scale) = LeadingEdgeStretchTransforms.Prepare(sourceCheck);
        translate.Y = 7d;
        scale.ScaleY = 1.125d;
        // 坐标宿主取两项共同的场景根，而不是目标项本身：不同项在面板中各有布局偏移。
        var captured = LeadingEdgeStretchRetarget.TryCapture(sourceCheck, scene);

        Assert.IsNotNull(captured, "应能从已布局且带变换的源指示条读取可见位姿");
        // 源项在场景顶部：指示条静止时 y=11..31、中心 21；向下平移 7 并以中心缩放 1.125 后为 16.75..39.25，中心 28。
        Assert.AreEqual(28d, captured.Value.Center, 1e-9d, "可见中心必须包含以中心为原点的缩放与平移");
        Assert.AreEqual(22.5d, captured.Value.VisibleExtent, 1e-9d, "可见长度必须包含源指示条当前的纵向缩放");

        // 目标项位于 y=44、高 60：指示条静止时在场景中的可见中心为 44 + 30 = 74。
        // 初始平移使目标可见中心等于源可见中心：-46 + 74 = 28。两项高度差（18px，静止中心相距 53px）
        // 和间距（2px 及 7px 平移）已全部通过坐标映射体现，只能计算一次。
        Assert.AreEqual(74d, targetPan.TranslatePoint(new Point(0d, targetPan.Bounds.Height * 0.5d), scene)!.Value.Y, 1e-9d);
        Assert.IsTrue(LeadingEdgeStretchRetarget.TryResolveInitialPose(
            captured.Value, 74d, targetCheck.Height, 1d, out var initialCenter, out var initialStretch));
        Assert.AreEqual(-46d, initialCenter, 1e-9d);
        Assert.AreEqual(0.125d, initialStretch, 1e-9d);
        Assert.AreEqual(captured.Value.Center, initialCenter + 74d, 1e-9d, "初始平移应精确保留源可见中心");
        Assert.AreEqual(captured.Value.VisibleExtent, targetCheck.Height * (1d + initialStretch), 1e-9d, "初始缩放应精确保留源可见长度");

        // 目标静止且无拉伸时：源可见中心即目标静止中心，初始平移为 0、伸长为 0。
        sourceCheck.RenderTransform = null;
        scene.Measure(new Size(40d, 104d));
        scene.Arrange(new Rect(0d, 0d, 40d, 104d));
        var restPose = LeadingEdgeStretchRetarget.TryCapture(sourceCheck, scene);
        Assert.IsNotNull(restPose);
        Assert.AreEqual(21d, restPose.Value.Center, 1e-9d);
        Assert.AreEqual(20d, restPose.Value.VisibleExtent, 1e-9d);
        Assert.IsTrue(LeadingEdgeStretchRetarget.TryResolveInitialPose(restPose.Value, 74d, 20d, 1d, out var restCenter, out var restStretch));
        Assert.AreEqual(-53d, restCenter, 1e-9d, "不同高度时静止交接的起点应为源静止中心相对目标静止中心的真实位移");
        Assert.AreEqual(0d, restStretch, 1e-9d);
    }

    [TestMethod]
    public void CaptureIncludesInnerContainerHoverScale()
    {
        var scene = ArrangeScene(out _, out var target, out var sourceCheck, out var targetPan, out var targetCheck);
        var (translate, scale) = LeadingEdgeStretchTransforms.Prepare(sourceCheck);
        translate.Y = 7d;
        scale.ScaleY = 1.125d;
        // 目标项自身的内层容器在悬停/按下时略微缩小；指示条随容器一起被缩放。
        targetPan.RenderTransformOrigin = RelativePoint.Center;
        targetPan.RenderTransform = new ScaleTransform(1d, 0.98d);

        scene.Measure(new Size(40d, 104d));
        scene.Arrange(new Rect(0d, 0d, 40d, 104d));
        var captured = LeadingEdgeStretchRetarget.TryCapture(sourceCheck, scene);
        Assert.IsNotNull(captured);
        // 映射到场景根时，目标项自身的悬停缩放不影响源可见几何。
        Assert.AreEqual(28d, captured.Value.Center, 1e-9d);
        Assert.AreEqual(22.5d, captured.Value.VisibleExtent, 1e-9d);

        // 目标容器以中心为原点缩放：容器中心（场景 y=74）保持不动，即指示条静止时的可见中心。
        var targetRestCenter = targetPan.TranslatePoint(new Point(0d, targetPan.Bounds.Height * 0.5d), scene)!.Value.Y;
        Assert.AreEqual(74d, targetRestCenter, 1e-9d);
        Assert.AreEqual(targetRestCenter, targetCheck.TranslatePoint(new Point(0d, targetCheck.Bounds.Height * 0.5d), scene)!.Value.Y, 1e-9d,
            "目标静止时指示条中心与容器中心重合");
        Assert.AreEqual(19.6d, targetCheck.Bounds.Height * 0.98d, 1e-9d, "目标静止可见长度被容器缩放到 19.6");

        var ancestorScale = LeadingEdgeStretchRetarget.ReadVerticalScale(targetPan);
        Assert.AreEqual(0.98d, ancestorScale, 1e-12d);
        Assert.IsTrue(LeadingEdgeStretchRetarget.TryResolveInitialPose(
            captured.Value, targetRestCenter, targetCheck.Height, ancestorScale, out var initialCenter, out var initialStretch));

        // 平移量以容器局部像素计：经 0.98 倍祖先缩放后，场景中的可见中心应仍为 28。
        Assert.AreEqual(28d, targetRestCenter + initialCenter * ancestorScale, 1e-9d);
        // 目标静止可见长度为 20 × 0.98 = 19.6；初始缩放后可见长度应仍为 22.5。
        Assert.AreEqual(22.5d, targetCheck.Height * ancestorScale * (1d + initialStretch), 1e-9d);
        Assert.AreEqual(1d, LeadingEdgeStretchRetarget.ReadVerticalScale(targetCheck), 1e-12d, "指示条自身没有变换时纵向缩放为 1");

        // 无效输入必须被拒绝而不是产生 NaN。
        Assert.IsFalse(LeadingEdgeStretchRetarget.TryResolveInitialPose(captured.Value, 30d, 0d, 1d, out _, out _));
        Assert.IsFalse(LeadingEdgeStretchRetarget.TryResolveInitialPose(captured.Value, double.NaN, 20d, 1d, out _, out _));
        Assert.IsFalse(LeadingEdgeStretchRetarget.TryResolveInitialPose(new LeadingEdgeStretchVisiblePose(0d, 0d), 30d, 20d, 1d, out _, out _));
        Assert.IsFalse(LeadingEdgeStretchRetarget.TryResolveInitialPose(captured.Value, 30d, 20d, 0d, out _, out _));
    }

    /// <summary>新动画从源可见位姿接续：首帧不跳变，前缘沿行程到达终点，长度连续收回到静止高度。</summary>
    [TestMethod]
    public void RetargetedAnimationStartsFromInheritedStretchAndContractsSmoothly()
    {
        var check = new Border();
        var (translate, scale) = LeadingEdgeStretchTransforms.Prepare(check);
        const double extent = 20d;
        const double toCenter = 0d;
        const double targetRestCenter = 30d;
        // 源在上方、正在向下滑动并拉伸：可见中心比目标静止中心高 46px，可见长度 22.5px。
        var sourcePose = new LeadingEdgeStretchVisiblePose(targetRestCenter - 46d, 22.5d);
        Assert.IsTrue(LeadingEdgeStretchRetarget.TryResolveInitialPose(sourcePose, targetRestCenter, extent, 1d, out var fromCenter, out var fromStretch));
        translate.Y = fromCenter;
        scale.ScaleY = 1d + fromStretch;

        var animation = new LeadingEdgeStretchAnimation(
            LeadingEdgeStretchMotion.Default, translate, scale, StretchAxis.Vertical,
            fromCenter, toCenter, extent, fromStretch: fromStretch);

        var start = animation.EvaluateFrame(0d);
        Assert.AreEqual(fromCenter, start.Translate.Y, 1e-9d, "进度 0 的平移必须等于交接时写入的可见中心偏移");
        Assert.AreEqual(1d + fromStretch, start.ScaleY, 1e-9d, "进度 0 的缩放必须等于交接时写入的可见长度");
        Assert.AreEqual(sourcePose.Center, targetRestCenter + start.Translate.Y, 1e-9d);
        Assert.AreEqual(sourcePose.VisibleExtent, extent * start.ScaleY, 1e-9d);
        Assert.AreEqual(1d, start.ScaleX, 0d);

        var previousLeading = targetRestCenter + start.Translate.Y + extent * start.ScaleY * 0.5d;
        var previousScale = start.ScaleY;
        var direction = Math.Sign(toCenter - fromCenter);
        for (var i = 1; i <= 460; i++)
        {
            var frame = animation.EvaluateFrame(i / 460d);
            var leading = targetRestCenter + frame.Translate.Y + direction * extent * frame.ScaleY * 0.5d;
            // 只拉伸不收缩：缩放始终不小于 1；继承的伸长量从交接时的可见长度平滑过渡，
            // 不会先瞬间弹回未拉伸的静止尺寸（新一段行程可在此基础上继续叠加自身拉伸）。
            Assert.IsTrue(frame.ScaleY >= 1d - 1e-12d, $"进度 {i / 460d:0.000} 处缩放不应小于 1");
            Assert.IsTrue(frame.ScaleY <= 1d + fromStretch + animation.Motion.MaximumStretch + 1e-9d,
                $"进度 {i / 460d:0.000} 处缩放不应超过继承伸长量与最大拉伸之和");
            Assert.IsTrue(Math.Abs(frame.ScaleY - previousScale) < 0.02d, $"相邻采样之间长度不应跳变：{previousScale:0.00000} → {frame.ScaleY:0.00000}");
            if (i == 1)
                Assert.AreEqual(1d + fromStretch, frame.ScaleY, 0.01d, "刚交接的第一帧长度应仍接近源可见长度，不能掉回静止高度");
            if (direction > 0d)
                Assert.IsTrue(leading >= previousLeading - 1e-9d, $"向下运动时前缘不得回退：进度 {i / 460d:0.000}");
            else
                Assert.IsTrue(leading <= previousLeading + 1e-9d, $"向上运动时前缘不得回退：进度 {i / 460d:0.000}");
            previousLeading = leading;
            previousScale = frame.ScaleY;
        }

        var end = animation.EvaluateFrame(1d);
        Assert.AreEqual(toCenter, end.Translate.Y, 1e-9d, "终点应精确停靠在目标静止中心");
        Assert.AreEqual(1d, end.ScaleY, 1e-9d, "终点应完全收回拉伸，回到静止长度");
        Assert.AreEqual(targetRestCenter + extent * 0.5d, targetRestCenter + end.Translate.Y + extent * end.ScaleY * 0.5d, 1e-9d);
    }

    /// <summary>向上运动（从下方移向目标）时，继承的伸长量应同样从前缘（上缘）出发并平滑收回。</summary>
    [TestMethod]
    public void RetargetedUpwardAnimationUsesTheTopEdgeAsLeadingEdge()
    {
        const double extent = 20d;
        const double targetRestCenter = 30d;
        var check = new Border();
        var (translate, scale) = LeadingEdgeStretchTransforms.Prepare(check);
        var sourcePose = new LeadingEdgeStretchVisiblePose(targetRestCenter + 54d, 25d);
        Assert.IsTrue(LeadingEdgeStretchRetarget.TryResolveInitialPose(sourcePose, targetRestCenter, extent, 1d, out var fromCenter, out var fromStretch));
        Assert.AreEqual(54d, fromCenter, 1e-9d);
        Assert.AreEqual(0.25d, fromStretch, 1e-9d);
        var animation = new LeadingEdgeStretchAnimation(
            LeadingEdgeStretchMotion.Default, translate, scale, StretchAxis.Vertical,
            fromCenter, 0d, extent, fromStretch: fromStretch);

        var start = animation.EvaluateFrame(0d);
        Assert.AreEqual(54d, start.Translate.Y, 1e-9d);
        Assert.AreEqual(1.25d, start.ScaleY, 1e-9d);
        var startLeading = targetRestCenter + start.Translate.Y - extent * start.ScaleY * 0.5d;
        Assert.AreEqual(sourcePose.Center - sourcePose.VisibleExtent * 0.5d, startLeading, 1e-9d);

        var previousLeading = startLeading;
        for (var i = 1; i <= 200; i++)
        {
            var frame = animation.EvaluateFrame(i / 200d);
            var leading = targetRestCenter + frame.Translate.Y - extent * frame.ScaleY * 0.5d;
            Assert.IsTrue(leading <= previousLeading + 1e-9d, "向上运动时上缘前缘只能朝目标靠近");
            Assert.IsTrue(frame.ScaleY >= 1d - 1e-12d);
            previousLeading = leading;
        }
        var end = animation.EvaluateFrame(1d);
        Assert.AreEqual(0d, end.Translate.Y, 1e-9d);
        Assert.AreEqual(1d, end.ScaleY, 1e-9d);
    }

    [TestMethod]
    public void FromStretchZeroMatchesThePlainMotionPose()
    {
        var check = new Border();
        var (translate, scale) = LeadingEdgeStretchTransforms.Prepare(check);
        var motion = LeadingEdgeStretchMotion.Default;
        foreach (var fromCenter in new[] { -72d, -36d, 36d, 72d })
        {
            var plain = new LeadingEdgeStretchAnimation(motion, translate, scale, StretchAxis.Vertical, fromCenter, 0d, 20d);
            var withZeroStretch = new LeadingEdgeStretchAnimation(motion, translate, scale, StretchAxis.Vertical, fromCenter, 0d, 20d, fromStretch: 0d);
            foreach (var progress in new[] { 0d, 0.1d, 0.25d, 0.45d, 0.7d, 1d })
            {
                var expected = plain.EvaluateFrame(progress);
                var actual = withZeroStretch.EvaluateFrame(progress);
                Assert.AreEqual(expected.Translate.Y, actual.Translate.Y, 1e-12d);
                Assert.AreEqual(expected.ScaleY, actual.ScaleY, 1e-12d);
                var pose = motion.EvaluatePose(progress, fromCenter, 0d, 10d);
                Assert.AreEqual(pose.Center, actual.Translate.Y, 1e-12d);
                Assert.AreEqual(pose.ScaleAlongMotion, actual.ScaleY, 1e-12d);
            }
        }
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new LeadingEdgeStretchAnimation(motion, translate, scale, StretchAxis.Vertical, -10d, 0d, 20d, fromStretch: -0.1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new LeadingEdgeStretchAnimation(motion, translate, scale, StretchAxis.Vertical, -10d, 0d, 20d, fromStretch: double.NaN));
    }

    private static Grid ArrangeScene(
        out Grid source,
        out Grid target,
        out Border sourceCheck,
        out Grid targetPan,
        out Border targetCheck)
    {
        const double width = 40d;
        const double sourceHeight = 42d;
        const double targetHeight = 60d;
        const double gap = 2d;
        var totalHeight = sourceHeight + gap + targetHeight;

        source = new Grid
        {
            Height = sourceHeight,
            Width = width,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        sourceCheck = new Border
        {
            Width = 5d,
            Height = 20d,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        source.Children.Add(sourceCheck);

        target = new Grid
        {
            Height = targetHeight,
            Width = width,
            Margin = new Thickness(0d, sourceHeight + gap, 0d, 0d),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        targetPan = new Grid
        {
            Width = width,
            Height = targetHeight
        };
        targetCheck = new Border
        {
            Width = 5d,
            Height = 20d,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        targetPan.Children.Add(targetCheck);
        target.Children.Add(targetPan);

        var scene = new Grid
        {
            Width = width,
            Height = totalHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        scene.Children.Add(source);
        scene.Children.Add(target);
        scene.Measure(new Size(width, totalHeight));
        scene.Arrange(new Rect(0d, 0d, width, totalHeight));
        return scene;
    }
}
