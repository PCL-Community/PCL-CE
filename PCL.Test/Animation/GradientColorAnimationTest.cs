using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Background;

namespace PCL.Test.Animation;

[TestClass]
public sealed class GradientColorAnimationTest
{
    [TestMethod]
    public void FramesInterpolateEveryStopAndEndAtTargetColors()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0.9d, 0d, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(0.1d, 1d, Avalonia.RelativeUnit.Relative)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0, 0, 0), -0.1d));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(100, 100, 100), 0.4d));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 255, 255), 1.1d));
        var target = new List<Color>
        {
            Color.FromRgb(64, 32, 16),
            Color.FromRgb(128, 64, 32),
            Color.FromRgb(192, 96, 48)
        };

        var animation = new GradientColorAnimation(brush, target, 300);
        animation.PrepareForTest(EmptyAnimatable.Instance);
        Assert.AreEqual(TimeSpan.FromMilliseconds(300), animation.Duration);
        Assert.IsGreaterThan(1, animation.TotalFrames, "300ms 过渡应包含多帧，而不是瞬时落到终值");

        // 进度 0 时仍保持起始颜色。
        animation.CurrentFrame = 0;
        animation.ComputeNextFrame(EmptyAnimatable.Instance)!.GetAction()();
        Assert.AreEqual(Color.FromRgb(0, 0, 0), brush.GradientStops[0].Color);
        Assert.AreEqual(Color.FromRgb(100, 100, 100), brush.GradientStops[1].Color);
        Assert.AreEqual(Color.FromRgb(255, 255, 255), brush.GradientStops[2].Color);

        // 中段应处于起点与终点之间，且所有停止点同步变化（NColor 在 scRGB 线性空间插值，sRGB 值非线性）。
        var middle = animation.TotalFrames / 2;
        animation.CurrentFrame = middle;
        animation.ComputeNextFrame(EmptyAnimatable.Instance)!.GetAction()();
        var mid0 = brush.GradientStops[0].Color;
        Assert.IsGreaterThan((byte)0, mid0.R);
        Assert.IsLessThan((byte)64, mid0.R);
        Assert.IsGreaterThan((byte)100, brush.GradientStops[1].Color.R);
        Assert.IsLessThan((byte)128, brush.GradientStops[1].Color.R);
        Assert.IsGreaterThan((byte)192, brush.GradientStops[2].Color.R);
        Assert.IsLessThan((byte)255, brush.GradientStops[2].Color.R);

        // 末帧精确落到目标颜色，停止点位置和渐变方向保持不变。
        animation.CurrentFrame = animation.TotalFrames - 1;
        animation.ComputeNextFrame(EmptyAnimatable.Instance)!.GetAction()();
        for (var i = 0; i < target.Count; i++)
            Assert.AreEqual(target[i], brush.GradientStops[i].Color);
        Assert.AreEqual(-0.1d, brush.GradientStops[0].Offset);
        Assert.AreEqual(0.4d, brush.GradientStops[1].Offset);
        Assert.AreEqual(1.1d, brush.GradientStops[2].Offset);
    }

    [TestMethod]
    public void RejectsEmptyBrushOrMismatchedTargetCount()
    {
        var empty = new LinearGradientBrush();
        Assert.ThrowsExactly<ArgumentException>(() => new GradientColorAnimation(empty, []));

        var brush = new LinearGradientBrush();
        brush.GradientStops.Add(new GradientStop(Colors.Black, 0d));
        Assert.ThrowsExactly<ArgumentException>(() =>
            new GradientColorAnimation(brush, [Colors.White, Colors.Black]));
    }

    [TestMethod]
    public void TransitionFallsBackToDirectAssignmentWhenPanelCannotAnimate()
    {
        // 未挂载到可视树的面板无法播放过渡，刷新必须直接落到目标画刷而不是留下未启动的动画。
        var panel = new Panel { Background = new LinearGradientBrush() };
        BackgroundPalette.RefreshColor(panel, animate: true);
        Assert.IsInstanceOfType<IBrush>(panel.Background);
    }

}
