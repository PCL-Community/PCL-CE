using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Clock;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Easings;
using PCL.Core.UI.Animation.UIAccessProvider;

namespace PCL.Test.Animation;

[TestClass]
[DoNotParallelize]
public sealed class AnimationEngineTest
{
    [TestInitialize]
    public void Initialize()
    {
        AnimationService.RegisterValueProcessorsForTest();
        // These tests drive frames manually and must not depend on an Avalonia
        // dispatcher loop being active (the full test assembly may have initialized
        // Avalonia from another test).
        AnimationService.SetUiAccessProviderForTest(new SynchronousUiAccessProvider());
        AnimationService.Speed = 1d;
    }

    [TestCleanup]
    public void Cleanup()
    {
        AnimationService.ResetSpeed();
        AnimationService.ResetUiAccessProviderForTest();
    }

    [TestMethod]
    public void AbsoluteAnimationEndsAtTarget()
    {
        var owner = new NumberOwner
        {
            Value = 4d
        };
        var target = CreateTarget(owner);
        var animation = new DoubleFromToAnimation
        {
            From = 0d,
            HasFrom = true,
            To = 10d,
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        RunFrames(animation, target);

        Assert.AreEqual(10d, owner.Value, 1e-6d);
    }

    [TestMethod]
    public void RelativeAnimationAddsDeltaToCurrentValue()
    {
        var owner = new NumberOwner
        {
            Value = 5d
        };
        var target = CreateTarget(owner);
        var animation = new DoubleFromToAnimation
        {
            To = 7d,
            ValueType = AnimationValueType.Relative,
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        RunFrames(animation, target);

        Assert.AreEqual(12d, owner.Value, 1e-6d);
    }

    [TestMethod]
    public void ExplicitFromIsNotOverwritten()
    {
        var owner = new NumberOwner
        {
            Value = 5d
        };
        var target = CreateTarget(owner);
        var animation = new DoubleFromToAnimation
        {
            From = 0d,
            HasFrom = true,
            To = 10d,
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        animation.PrepareForTest(target);
        animation.CurrentFrame = 0;
        var frame = animation.ComputeNextFrame(target);

        Assert.IsNotNull(frame);
        frame.GetAction()();
        Assert.AreEqual(0d, owner.Value, 1e-6d);
    }

    [TestMethod]
    public void SpeedZeroAppliesFinalValueImmediately()
    {
        AnimationService.Speed = 0d;
        var owner = new NumberOwner
        {
            Value = 5d
        };
        var target = CreateTarget(owner);
        var animation = new DoubleFromToAnimation
        {
            To = 7d,
            ValueType = AnimationValueType.Relative,
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        var result = animation.RunFireAndForget(target);

        Assert.AreEqual(12d, owner.Value, 1e-6d);
        Assert.AreEqual(AnimationStatus.Completed, result.Status);
    }

    [TestMethod]
    public void SpeedMappingMatchesLegacyCurve()
    {
        Assert.AreEqual(0d, AnimationService.MapSpeedValue(0));
        Assert.AreEqual(1d, AnimationService.MapSpeedValue(9), 1e-6d);
        Assert.AreEqual(3d, AnimationService.MapSpeedValue(29), 1e-6d);
        Assert.AreEqual(200d, AnimationService.MapSpeedValue(30), 1e-6d);
    }

    [TestMethod]
    public void NonFiniteAnimationSpeedIsRejectedAndFiniteSpeedsStayConsistent()
    {
        AnimationService.Speed = 2d;
        var duration = TimeSpan.FromSeconds(1d);

        // NaN 与 ±∞ 不是合法速度：入口直接拒绝，且不改变此前的有效速度。
        foreach (var invalid in new[]
                 {
                     double.NaN,
                     double.PositiveInfinity,
                     double.NegativeInfinity
                 })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                AnimationService.Speed = invalid);
            Assert.AreEqual(2d, AnimationService.Speed);
            Assert.IsFalse(AnimationService.IsInstant, $"拒绝 {invalid} 后不应切换到瞬时模式");
            Assert.IsTrue(AnimationService.IsEnabled);
            Assert.AreEqual(
                TimeSpan.FromMilliseconds(500d),
                AnimationService.ScaleDuration(duration));
        }

        // 所有有限值仍可设置，瞬时判定与时长缩放保持同一套规则（≤ 0 或 ≥ 200 为瞬时）。
        foreach (var speed in new[]
                 {
                     0d,
                     -0d,
                     -1d,
                     -200d,
                     1d,
                     3d,
                     199.9d,
                     200d,
                     500d,
                     double.MaxValue
                 })
        {
            AnimationService.Speed = speed;
            Assert.AreEqual(speed, AnimationService.Speed);
            var instant = speed is <= 0d or >= 200d;
            Assert.AreEqual(instant, AnimationService.IsInstant, $"速度 {speed} 的瞬时判定应一致");
            Assert.AreEqual(!instant, AnimationService.IsEnabled);
            var scaled = AnimationService.ScaleDuration(duration);
            if (instant)
                Assert.AreEqual(TimeSpan.Zero, scaled);
            else
                Assert.AreEqual(
                    TimeSpan.FromTicks((long)Math.Round(duration.Ticks / speed)),
                    scaled);
        }

        // 配置映射只产生有限值，不会把 NaN 带进 Speed。
        for (var value = -5; value <= 40; value++)
            Assert.IsTrue(double.IsFinite(AnimationService.MapSpeedValue(value)));
    }

    private static ClrAnimatable<NumberOwner, double> CreateTarget(NumberOwner owner)
    {
        return new ClrAnimatable<NumberOwner, double>(
            owner,
            static value => value.Value,
            static (value, next) => value.Value = next);
    }

    private static void RunFrames(
        FromToAnimationBase<double> animation,
        IAnimatable target,
        Action<int, double>? onFrame = null)
    {
        animation.PrepareForTest(target);
        for (var frameIndex = 0; frameIndex < animation.TotalFrames; frameIndex++)
        {
            animation.CurrentFrame = frameIndex;
            var frame = animation.ComputeNextFrame(target);
            Assert.IsNotNull(frame);
            frame.GetAction()();
            onFrame?.Invoke(frameIndex, frameIndex / (double)(animation.TotalFrames - 1));
        }
    }

    [TestMethod]
    public void NullInitialValueWithoutFromUsesDefault()
    {
        var animation = new DoubleFromToAnimation
        {
            To = 7d,
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        animation.PrepareForTest(EmptyAnimatable.Instance);

        Assert.AreEqual(AnimationStatus.Running, animation.Status);
        Assert.IsNotNull(animation.ComputeNextFrame(EmptyAnimatable.Instance));
    }

    [TestMethod]
    public void FireAndForgetWithNullInitialValueDoesNotThrow()
    {
        AnimationService.Speed = 0d;
        var animation = new DoubleFromToAnimation
        {
            To = 5d,
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        var result = animation.RunFireAndForget(EmptyAnimatable.Instance);
        Assert.AreEqual(AnimationStatus.Completed, result.Status);
    }

    [TestMethod]
    public void NullInitialColorUsesExplicitFrom()
    {
        var animation = new NColorFromToAnimation
        {
            From = new NColor(1d, 2d, 3d),
            HasFrom = true,
            To = new NColor(4d, 5d, 6d),
            Duration = TimeSpan.FromSeconds(1),
            Easing = new LinearEasing()
        };

        animation.PrepareForTest(EmptyAnimatable.Instance);

        Assert.AreEqual(AnimationStatus.Running, animation.Status);
        Assert.IsNotNull(animation.ComputeNextFrame(EmptyAnimatable.Instance));
    }

    [TestMethod]
    public void SuspensionScopeIsReentrant()
    {
        Assert.IsFalse(AnimationService.IsSuspended);
        using (AnimationService.SuspendControl())
        {
            Assert.IsTrue(AnimationService.IsSuspended);
            using (AnimationService.SuspendControl())
            {
                Assert.IsTrue(AnimationService.IsSuspended);
            }

            Assert.IsTrue(AnimationService.IsSuspended);
        }

        Assert.IsFalse(AnimationService.IsSuspended);
    }

    [TestMethod]
    public void ActionAnimationRunsImmediatelyWhenDisabled()
    {
        AnimationService.Speed = 0d;
        var called = 0;
        var animation = new ActionAnimation(() => called++);

        var result = animation.RunFireAndForget(EmptyAnimatable.Instance);

        Assert.AreEqual(1, called);
        Assert.AreEqual(AnimationStatus.Completed, result.Status);
    }

    [TestMethod]
    public void LegacyFluentEasingKeepsEndpointAndPowerCurve()
    {
        var ease = new FluentEaseOut(EasePower.Weak);

        Assert.AreEqual(0d, ease.Ease(0d), 1e-6d);
        Assert.AreEqual(1d, ease.Ease(1d), 1e-6d);
        Assert.AreEqual(0.75d, ease.Ease(0.5d), 1e-6d);
    }

    [TestMethod]
    public void CubicBezierEasingPreservesEndpoints()
    {
        var ease = new CubicBezierEasing(0.25d, 0.70d, 0.30d, 1d);

        Assert.AreEqual(0d, ease.Ease(0d), 0d);
        Assert.AreEqual(1d, ease.Ease(1d), 0d);
        Assert.AreEqual(0d, ease.Ease(-0.1d), 0d);
        Assert.AreEqual(1d, ease.Ease(1.1d), 0d);
        // 线性曲线与恒等映射一致。
        var linear = new CubicBezierEasing(0.25d, 0.25d, 0.75d, 0.75d);
        foreach (var progress in new[]
                 {
                     0d,
                     0.1d,
                     0.25d,
                     0.5d,
                     0.75d,
                     0.9d,
                     1d
                 })
            Assert.AreEqual(progress, linear.Ease(progress), 1e-6d);
        // 控制点可以越过终值：先冲高再回落。
        var overshoot = new CubicBezierEasing(0.2d, 1.6d, 0.4d, 0.9d);
        Assert.AreEqual(0d, overshoot.Ease(0d), 0d);
        Assert.AreEqual(1d, overshoot.Ease(1d), 0d);
        Assert.IsGreaterThan(1d, overshoot.Ease(0.3d));
    }

    [TestMethod]
    public void CubicBezierEasingRejectsOutOfRangeControlPoints()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new CubicBezierEasing(-0.01d, 0d, 0.5d, 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new CubicBezierEasing(0.5d, 0d, 1.01d, 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new CubicBezierEasing(0.5d, double.NaN, 0.5d, 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new CubicBezierEasing(0.5d, 0d, 0.5d, double.PositiveInfinity));
    }

    [TestMethod]
    public void AnimationGroupPreservesAfterOrderingWhenDisabled()
    {
        AnimationService.Speed = 0d;
        var calls = new List<int>();

        AnimationService.Run(
            new List<IAnimation>
            {
                new ActionAnimation(() => calls.Add(1)),
                new ActionAnimation(() => calls.Add(2)),
                new ActionAnimation(() => calls.Add(3), true)
            },
            "test-order");

        Assert.AreSequenceEqual(
            [
                1,
                2,
                3
            ],
            calls);
    }

    [TestMethod]
    public void ReplacingAnInstantGroupStopsItsRemainingCallbacks()
    {
        const string name = nameof(ReplacingAnInstantGroupStopsItsRemainingCallbacks);
        AnimationService.Speed = 0d;
        var calls = new List<int>();

        AnimationService.Run(
            new List<IAnimation>
            {
                new ActionAnimation(() =>
                {
                    calls.Add(1);
                    AnimationService.Run(new ActionAnimation(() => calls.Add(2)), name);
                }),
                new ActionAnimation(() => calls.Add(3)),
                new ActionAnimation(() => calls.Add(4), true)
            },
            name);

        Assert.AreSequenceEqual([1, 2], calls);
        Assert.IsFalse(AnimationService.IsAnimationRunning(name));
    }

    [TestMethod]
    public void CancelingAnInstantChildGroupDoesNotBlockItsParent()
    {
        const string name = nameof(CancelingAnInstantChildGroupDoesNotBlockItsParent);
        AnimationService.Speed = 0d;
        var called = false;
        var child = new ParallelAnimationGroup
        {
            Name = name
        };
        child.Children.Add(new ActionAnimation(() => AnimationService.CancelAnimationByName(name)));
        var parent = new SequentialAnimationGroup();
        parent.Children.Add(child);
        parent.Children.Add(new ActionAnimation(() => called = true));

        parent.RunFireAndForget(EmptyAnimatable.Instance);

        Assert.AreEqual(AnimationStatus.Completed, parent.Status);
        Assert.AreEqual(AnimationStatus.Canceled, child.Status);
        Assert.IsTrue(called);
    }

    [TestMethod]
    public async Task RenderingClockSamplesFromStartAndResetsOnRestart()
    {
        await Dispatcher.UIThread.InvokeAsync(VerifyClockRestart);
    }

    private static void VerifyClockRestart()
    {
        using var clock = new AvaloniaRenderingClock(50);
        var frames = new List<long>();
        clock.Tick += (_, frame) => frames.Add(frame);

        clock.Start();
        foreach (var milliseconds in new[]
                 {
                     0,
                     10,
                     20,
                     30,
                     40,
                     80
                 })
            clock.OnFrame(TimeSpan.FromMilliseconds(milliseconds));
        clock.Stop();
        clock.OnFrame(TimeSpan.FromMilliseconds(100));
        clock.Start();
        clock.OnFrame(TimeSpan.FromMilliseconds(120));
        clock.OnFrame(TimeSpan.FromMilliseconds(140));

        Assert.AreSequenceEqual([1L, 2L, 4L, 1L], frames);
    }

    [TestMethod]
    public async Task RenderingClockContinuesAfterChangingRate()
    {
        await Dispatcher.UIThread.InvokeAsync(VerifyClockRateChange);
    }

    private static void VerifyClockRateChange()
    {
        using var clock = new AvaloniaRenderingClock(50);
        var frames = new List<long>();
        clock.Tick += (_, frame) => frames.Add(frame);

        clock.Start();
        clock.OnFrame(TimeSpan.Zero);
        clock.OnFrame(TimeSpan.FromMilliseconds(200));
        clock.Fps = 25;
        clock.OnFrame(TimeSpan.FromMilliseconds(220));
        clock.OnFrame(TimeSpan.FromMilliseconds(260));
        clock.Fps = int.MaxValue;
        clock.OnFrame(TimeSpan.FromMilliseconds(270));
        clock.Fps = 100;
        clock.OnFrame(TimeSpan.FromMilliseconds(280));
        clock.OnFrame(TimeSpan.FromMilliseconds(290));

        Assert.AreSequenceEqual([10L, 11L, 12L, 13L], frames);
    }

    [TestMethod]
    public void DelayedAnimationKeepsItsScheduledProgressWhenFirstFrameIsLate()
    {
        AnimationService.Speed = 2d;
        var owner = new NumberOwner();
        var target = CreateTarget(owner);
        var animation = new DoubleFromToAnimation
        {
            To = 10d,
            Delay = TimeSpan.FromMilliseconds(500),
            Duration = TimeSpan.FromSeconds(1)
        };
        animation.PrepareForTest(target);
        var clock = (IClockSampledAnimation)animation;
        var start = Stopwatch.Frequency;
        animation.ArmClockWithDelay(start);

        Assert.IsFalse(clock.SampleClock(start + Stopwatch.Frequency / 8));
        Assert.IsTrue(clock.SampleClock(start + Stopwatch.Frequency / 2));
        animation.ComputeNextFrame(target)!.Apply();
        Assert.AreEqual(5d, owner.Value, 1e-6d);
        Assert.IsTrue(clock.SampleClock(start + Stopwatch.Frequency));
        animation.ComputeNextFrame(target)!.Apply();
        Assert.AreEqual(10d, owner.Value, 1e-6d);
        Assert.IsTrue(clock.IsClockFinished);
    }

    [TestMethod]
    public void ElasticEaseOutMatchesLegacyCurve()
    {
        var ease = new ElasticEaseOut(EasePower.Weak);

        Assert.AreEqual(0d, ease.Ease(0d), 1e-6d);
        Assert.AreEqual(0.6122377311846043d, ease.Ease(0.25d), 1e-6d);
        Assert.AreEqual(1.3927820463649314d, ease.Ease(0.5d), 1e-6d);
        Assert.AreEqual(0.9329678868688169d, ease.Ease(0.75d), 1e-6d);
        Assert.AreEqual(1d, ease.Ease(1d), 1e-6d);
    }

    [TestMethod]
    public void ScaleTransformAnimationResetsOriginToCenter()
    {
        var border = new Border
        {
            RenderTransformOrigin = RelativePoint.TopLeft,
            RenderTransform = new ScaleTransform(1d, 1d)
        };

        _ = new ScaleTransformAnimation(border, -0.1d, 1000);

        Assert.AreEqual(RelativePoint.Center, border.RenderTransformOrigin);
    }

    [TestMethod]
    public void CallbackAnimationReceivesFrameDeltas()
    {
        var deltas = new List<double>();
        var animation = new DoubleAnimation(delta => deltas.Add(delta), -10d, 1000);
        var target = animation.Target!;

        animation.PrepareForTest(target);
        for (var frameIndex = 0; frameIndex < animation.TotalFrames; frameIndex++)
        {
            animation.CurrentFrame = frameIndex;
            var frame = animation.ComputeNextFrame(target);
            Assert.IsNotNull(frame);
            frame.GetAction()();
        }

        Assert.AreEqual(-10d, deltas.Sum(), 1e-6d);
        Assert.IsTrue(deltas.All(delta => delta <= 1e-9d));
    }

    [TestMethod]
    public void ParallelRelativeAnimationsCompose()
    {
        var owner = new NumberOwner();
        var target = CreateTarget(owner);
        var first = new DoubleFromToAnimation
        {
            To = 5d,
            ValueType = AnimationValueType.Relative,
            Duration = TimeSpan.FromSeconds(1d),
            Easing = new LinearEasing()
        };
        var second = new DoubleFromToAnimation
        {
            To = 11d,
            ValueType = AnimationValueType.Relative,
            Duration = TimeSpan.FromSeconds(1d),
            Easing = new LinearEasing()
        };

        first.PrepareForTest(target);
        second.PrepareForTest(target);

        for (var frameIndex = 0; frameIndex < first.TotalFrames; frameIndex++)
        {
            first.CurrentFrame = frameIndex;
            first.ComputeNextFrame(target)!.GetAction()();

            second.CurrentFrame = frameIndex;
            second.ComputeNextFrame(target)!.GetAction()();
        }

        Assert.AreEqual(16d, owner.Value, 1e-6d);
    }

    [TestMethod]
    public void TranslateYAnimationsCompose()
    {
        var border = new Border
        {
            RenderTransform = new TranslateTransform(0d, -16d)
        };
        var first = new TranslateYAnimation(border, 5d, 1000);
        var second = new TranslateYAnimation(border, 11d, 1000);

        first.PrepareForTest(first.Target!);
        second.PrepareForTest(second.Target!);

        for (var frameIndex = 0; frameIndex < first.TotalFrames; frameIndex++)
        {
            first.CurrentFrame = frameIndex;
            first.ComputeNextFrame(first.Target!)!.GetAction()();

            second.CurrentFrame = frameIndex;
            second.ComputeNextFrame(second.Target!)!.GetAction()();
        }

        var transform = (TranslateTransform)border.RenderTransform!;
        Assert.AreEqual(0d, transform.Y, 1e-6d);
    }

    [TestMethod]
    public void ClockSampleUsesElapsedTimeInsteadOfFrameSteps()
    {
        var fresh = new NumberOwner
        {
            Value = 5d
        };
        var freshTarget = CreateTarget(fresh);
        var started = new DoubleFromToAnimation
        {
            To = 7d,
            ValueType = AnimationValueType.Relative,
            Duration = TimeSpan.FromMilliseconds(200),
            Easing = new LinearEasing()
        };
        started.PrepareForTest(freshTarget);
        started.ArmClock(Stopwatch.GetTimestamp());
        started.ComputeNextFrame(freshTarget)!.GetAction()();
        Assert.IsFalse(started.IsClockFinished);
        Assert.AreEqual(5d, fresh.Value, 0.05d);

        var finishedOwner = new NumberOwner
        {
            Value = 5d
        };
        var finishedTarget = CreateTarget(finishedOwner);
        var finished = new DoubleFromToAnimation
        {
            To = 7d,
            ValueType = AnimationValueType.Relative,
            Duration = TimeSpan.FromMilliseconds(200),
            Easing = new LinearEasing()
        };
        finished.PrepareForTest(finishedTarget);
        finished.ArmClock(Stopwatch.GetTimestamp() - Stopwatch.Frequency / 4);
        finished.ComputeNextFrame(finishedTarget)!.GetAction()();
        Assert.IsTrue(finished.IsClockFinished);
        Assert.AreEqual(12d, finishedOwner.Value, 1e-6d);
    }

    [TestMethod]
    public void SpeedScalesDurationAndClockSamplingInversely()
    {
        var fastOwner = new NumberOwner
        {
            Value = 0d
        };
        var fastTarget = CreateTarget(fastOwner);
        var fast = new DoubleFromToAnimation
        {
            From = 0d,
            HasFrom = true,
            To = 10d,
            Duration = TimeSpan.FromMilliseconds(400),
            Easing = new LinearEasing()
        };

        AnimationService.Speed = 2d;
        fast.PrepareForTest(fastTarget);
        Assert.AreEqual(
            TimeSpan.FromMilliseconds(200),
            AnimationService.ScaleDuration(fast.Duration));
        Assert.AreEqual((int)Math.Round(0.2d * AnimationService.Fps), fast.TotalFrames);

        // 2x 速度下 400ms 动画应在 200ms 完成（已过 250ms）。
        fast.ArmClock(Stopwatch.GetTimestamp() - Stopwatch.Frequency / 4);
        fast.ComputeNextFrame(fastTarget)!.GetAction()();
        Assert.IsTrue(fast.IsClockFinished);
        Assert.AreEqual(10d, fastOwner.Value, 1e-6d);

        var slowOwner = new NumberOwner
        {
            Value = 0d
        };
        var slowTarget = CreateTarget(slowOwner);
        var slow = new DoubleFromToAnimation
        {
            From = 0d,
            HasFrom = true,
            To = 10d,
            Duration = TimeSpan.FromSeconds(10),
            Easing = new LinearEasing()
        };

        AnimationService.Speed = 0.5d;
        slow.PrepareForTest(slowTarget);
        Assert.AreEqual(TimeSpan.FromSeconds(20), AnimationService.ScaleDuration(slow.Duration));
        Assert.AreEqual((int)Math.Round(20d * AnimationService.Fps), slow.TotalFrames);

        // 0.5x 速度下 10s 动画实际播放 20s：仅过去 1s 时进度约 1/20，远未结束。
        slow.ArmClock(Stopwatch.GetTimestamp() - Stopwatch.Frequency);
        slow.ComputeNextFrame(slowTarget)!.GetAction()();
        Assert.IsFalse(slow.IsClockFinished);
        Assert.AreEqual(0.5d, slowOwner.Value, 0.5d);
    }

    [TestMethod]
    public void InstantSpeedDisablesIsEnabled()
    {
        AnimationService.Speed = 0d;
        Assert.IsFalse(AnimationService.IsEnabled);
        Assert.IsTrue(AnimationService.IsInstant);

        AnimationService.Speed = 200d;
        Assert.IsFalse(AnimationService.IsEnabled);
        Assert.IsTrue(AnimationService.IsInstant);

        AnimationService.Speed = 1d;
        Assert.IsTrue(AnimationService.IsEnabled);
        Assert.IsFalse(AnimationService.IsInstant);
    }

    [TestMethod]
    public void ChangingSpeedMidAnimationKeepsStartedSpan()
    {
        var owner = new NumberOwner
        {
            Value = 0d
        };
        var target = CreateTarget(owner);
        var animation = new DoubleFromToAnimation
        {
            From = 0d,
            HasFrom = true,
            To = 10d,
            Duration = TimeSpan.FromSeconds(10),
            Easing = new LinearEasing()
        };

        AnimationService.Speed = 1d;
        animation.PrepareForTest(target);

        // 播放途中把速度改成 3x，已启动动画仍按启动时的 10s 跨度推进。
        AnimationService.Speed = 3d;
        animation.ArmClock(Stopwatch.GetTimestamp() - Stopwatch.Frequency * 2);
        animation.ComputeNextFrame(target)!.GetAction()();
        Assert.IsFalse(animation.IsClockFinished);
        Assert.AreEqual(2d, owner.Value, 0.5d);
    }

    [TestMethod]
    public void FasterSpeedFinishesAnArmedClockSoonerAndSlowerTakesLonger()
    {
        DoubleFromToAnimation Create()
        {
            return new DoubleFromToAnimation
            {
                From = 0d,
                HasFrom = true,
                To = 10d,
                Duration = TimeSpan.FromMilliseconds(400),
                Easing = new LinearEasing()
            };
        }

        // 0.5x：400ms 动画实际 800ms，经过 400ms 时只走一半，不应结束。
        AnimationService.Speed = 0.5d;
        var slowOwner = new NumberOwner
        {
            Value = 0d
        };
        var slow = Create();
        slow.PrepareForTest(CreateTarget(slowOwner));
        slow.ArmClock(Stopwatch.GetTimestamp() - Stopwatch.Frequency * 400 / 1000);
        slow.ComputeNextFrame(CreateTarget(slowOwner))!.GetAction()();
        Assert.IsFalse(slow.IsClockFinished, "0.5x 速度应让动画变慢而不是变快");
        Assert.AreEqual(5d, slowOwner.Value, 0.6d);

        // 2x：400ms 动画实际 200ms，经过 250ms 已经到站。
        AnimationService.Speed = 2d;
        var fastOwner = new NumberOwner
        {
            Value = 0d
        };
        var fast = Create();
        fast.PrepareForTest(CreateTarget(fastOwner));
        fast.ArmClock(Stopwatch.GetTimestamp() - Stopwatch.Frequency / 4);
        fast.ComputeNextFrame(CreateTarget(fastOwner))!.GetAction()();
        Assert.IsTrue(fast.IsClockFinished);
        Assert.AreEqual(10d, fastOwner.Value, 1e-6d);
    }

    [TestMethod]
    public void SmoothSpringEasingDefaultIsFastUnderdampedWithLateVisibleBounce()
    {
        var ease = new SmoothSpringEasing();
        Assert.AreEqual(0d, ease.Ease(0d), 1e-12d);
        Assert.AreEqual(1d, ease.Ease(1d), 1e-12d);
        Assert.IsTrue(ease.Overshoots);

        // 起步要快：一百毫秒内已走过大半行程，不再像过阻尼那样慢吞吞地爬。
        Assert.IsGreaterThan(0.15d, ease.Ease(0.1d), $"10% 时长应已明显起步，实际 {ease.Ease(0.1d):0.000}");
        Assert.IsGreaterThan(0.50d, ease.Ease(0.2d), $"20% 时长应已过半，实际 {ease.Ease(0.2d):0.000}");
        Assert.IsGreaterThan(0.80d, ease.Ease(0.3d), $"30% 时长应已接近展开，实际 {ease.Ease(0.3d):0.000}");

        // 约 107ms 越过自然高度，约 145ms 到达峰值（+5.1%，约 56% 进度），之后单调回落、末尾平滑收回。
        var maxValue = 0d;
        var maxAt = 0d;
        for (var i = 0; i <= 1000; i++)
        {
            var progress = i / 1000d;
            var value = ease.Ease(progress);
            Assert.IsTrue(double.IsFinite(value));
            Assert.IsLessThanOrEqualTo(
                SmoothSpringEasing.DefaultOvershootFactor,
                value,
                $"进度 {progress:0.000} 处越过预留回弹上限");
            if (value > maxValue)
            {
                maxValue = value;
                maxAt = progress;
            }
        }

        Assert.IsTrue(
            maxValue - 1d is > 0.04d and < 0.06d,
            $"默认回弹应约 5%（可见但克制），实际峰值 {maxValue:0.0000}");
        Assert.IsTrue(maxAt is > 0.53d and < 0.59d, $"回弹峰值应出现在约 56% 进度处，实际 {maxAt:0.000}");

        // 峰值之后持续向终点收回、不再次回升；末尾 10% 仍在收回一小段，下边缘完成“外扩再收回”。
        var previous = maxValue;
        for (var i = 565; i <= 1000; i++)
        {
            var value = ease.Ease(i / 1000d);
            Assert.IsLessThanOrEqualTo(
                previous + 1e-9d,
                value,
                $"峰值后不应再次回升（{i / 1000d:0.000}：{previous:0.00000} → {value:0.00000}）");
            previous = value;
        }

        Assert.IsGreaterThan(
            0.003d,
            ease.Ease(0.9d) - 1d,
            $"90% 进度应仍高于终点，实际超出 {ease.Ease(0.9d) - 1d:0.0000}");
        Assert.IsGreaterThan(ease.Ease(0.9d), ease.Ease(0.8d), "回弹段应持续向终点回收");
        Assert.IsTrue(ease.Ease(0.35d) < 1d && ease.Ease(0.42d) > 1d, "约 107ms（41% 进度）应越过自然高度");

        // 峰值前每个单位时间都在前进，不存在卡顿平台（起步即有明显速度，不是慢慢爬）。
        for (var i = 1; i <= 550; i++)
        {
            var slope = (ease.Ease(i / 1000d) - ease.Ease((i - 1) / 1000d)) * 1000d;
            Assert.IsGreaterThan(0d, slope, $"到达峰值前速度应为正（进度 {i / 1000d:0.000}，速度 {slope:0.0000}）");
        }

        Assert.IsLessThan(0d, (ease.Ease(0.60d) - ease.Ease(0.59d)) * 1000d, "峰值后速度应转负，开始向终点回收");

        // 默认时长仍为 260ms：峰值在 145ms 左右，剩余约 115ms 用于收回，不是一路减速爬到终点。
        Assert.AreEqual(0.26d, SmoothSpringEasing.DefaultDurationSeconds, 1e-12d);
        var totalSeconds = SmoothSpringEasing.DefaultDurationSeconds;
        Assert.IsLessThanOrEqualTo(
            0.30d,
            totalSeconds,
            $"默认总时长应明显短于原先的 0.45s，实际 {totalSeconds:0.000}s");
        var peakSeconds = totalSeconds * maxAt;
        Assert.IsTrue(
            peakSeconds is > 0.138d and < 0.152d,
            $"回弹峰值应在约 145ms，实际 {peakSeconds * 1000d:0}ms");
    }

    [TestMethod]
    public void SmoothSpringEasingCriticalAndOverdampedRemainMonotonicAndSlower()
    {
        foreach (var damping in new[]
                 {
                     1d,
                     2.5d
                 })
        {
            var ease = new SmoothSpringEasing(damping);
            Assert.IsFalse(ease.Overshoots);
            Assert.AreEqual(0d, ease.Ease(0d), 1e-12d);
            Assert.AreEqual(1d, ease.Ease(1d), 1e-12d);

            var previous = 0d;
            for (var i = 1; i <= 200; i++)
            {
                var value = ease.Ease(i / 200d);
                Assert.IsTrue(double.IsFinite(value), $"ζ={damping} 采样值必须有限");
                Assert.IsGreaterThanOrEqualTo(
                    previous - 1e-12d,
                    value,
                    $"ζ={damping} 不应回弹（{i / 200d:0.000}：{previous:0.0000} → {value:0.0000}）");
                Assert.IsLessThanOrEqualTo(1d + 1e-12d, value, $"ζ={damping} 不应越过终点");
                previous = value;
            }

            Assert.IsGreaterThan(
                0.5d,
                ease.Ease(0.5d),
                $"ζ={damping} 中段应已过半，实际 {ease.Ease(0.5d):0.000}");
            // 过阻尼在同一固有频率下明显更慢，末段仍在向终点推进（Avalonia 自带版本会把它当成临界阻尼）。
            Assert.IsGreaterThan(ease.Ease(0.8d), ease.Ease(0.9d), $"ζ={damping} 末段仍应向终点推进");
        }

        Assert.IsGreaterThan(0.99d, new SmoothSpringEasing(1d).Ease(0.9d), "临界阻尼末段应已贴近终点");
        // 过阻尼确实比临界阻尼更慢、更平缓。
        Assert.IsLessThan(
            new SmoothSpringEasing(1d).Ease(0.25d),
            new SmoothSpringEasing(2.5d).Ease(0.25d));
        Assert.IsLessThan(
            new SmoothSpringEasing(1d).Ease(0.9d),
            new SmoothSpringEasing(2.5d).Ease(0.9d));
    }

    [TestMethod]
    public void SmoothSpringEasingValidateArgumentsAndNormalizePhysicalResponse()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new SmoothSpringEasing(0d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new SmoothSpringEasing(-0.5d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new SmoothSpringEasing(double.NaN));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new SmoothSpringEasing(double.PositiveInfinity));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new SmoothSpringEasing(angularFrequency: 0d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new SmoothSpringEasing(angularFrequency: double.PositiveInfinity));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new SmoothSpringEasing(durationSeconds: 0d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new SmoothSpringEasing(durationSeconds: double.NaN));

        // 欠阻尼不再非法：极小阻尼比也能正常返回有限值并产生明显回弹。
        var light = new SmoothSpringEasing(0.1d);
        Assert.IsTrue(light.Overshoots);
        Assert.IsTrue(double.IsFinite(light.Ease(0.5d)) && light.Ease(0.5d) > 1d);

        var ease = new SmoothSpringEasing();
        Assert.AreEqual(SmoothSpringEasing.DefaultDamping, ease.Damping, 1e-12d);
        Assert.AreEqual(SmoothSpringEasing.DefaultAngularFrequency, ease.AngularFrequency, 1e-12d);
        Assert.AreEqual(SmoothSpringEasing.DefaultDurationSeconds, ease.DurationSeconds, 1e-12d);
        Assert.AreEqual(0.69d, ease.Damping, 1e-12d);
        Assert.AreEqual(30d, ease.AngularFrequency, 1e-12d);
        Assert.AreEqual(0.26d, ease.DurationSeconds, 1e-12d);
        // 物理响应：0 时刻位移为 0，初速度为 0（从静止缓缓起步）。
        Assert.AreEqual(0d, ease.EvaluateAt(0d), 1e-15d);
        var early = ease.EvaluateAt(0.013d);
        Assert.IsTrue(early > 0d && early < 0.08d, $"刚开始的 13ms 位移应很小，实际 {early:0.00000}");
        // 未归一化的物理响应在约 145ms 达到峰值（约 1.050），到 260ms 时已回落到 1 以下（约 0.999）；
        // 按终点值归一化后 Ease(1) 精确为 1，曲线从峰值单调收回到 1、不再下穿。
        Assert.IsGreaterThan(1d, ease.EvaluateAt(0.145d), "物理响应应在约 145ms 越过 1");
        Assert.IsTrue(ease.EvaluateAt(0.26d) is > 0.98d and < 1d, "物理响应到 260ms 时应已回落到 1 以下");
        Assert.IsGreaterThan(ease.EvaluateAt(0.26d), ease.EvaluateAt(0.145d), "物理峰值应出现在约 145ms");
        Assert.IsGreaterThan(1.05d, ease.Ease(0.145d / 0.26d), "归一化后的峰值应约 +5.1%");
        Assert.IsGreaterThan(1d, ease.Ease(0.9d), "归一化曲线在末段应仍略高于终点并收回到 1");
        // 大时间、大阻尼下指数形式保持有限并趋近 1，不会出现 0·∞ 的 NaN。
        Assert.IsTrue(double.IsFinite(ease.EvaluateAt(0.26d)));
        var slow = new SmoothSpringEasing(2d, 15d, 100d);
        Assert.IsTrue(
            double.IsFinite(slow.EvaluateAt(100d)) && slow.EvaluateAt(100d) > 0d,
            "大时间参数不应溢出成 NaN");
        var huge = new SmoothSpringEasing(50d, 1000d, 1000d);
        Assert.IsTrue(
            double.IsFinite(huge.EvaluateAt(1000d)) && huge.EvaluateAt(1000d) > 0d,
            "极端参数下也不应溢出成 NaN");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ease.EvaluateAt(-0.01d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ease.EvaluateAt(0.27d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ease.EvaluateAt(double.NaN));

        // 范围外沿用项目基类约定：负进度为 0，超过 1 为 1。
        Assert.AreEqual(0d, ease.Ease(-0.2d), 0d);
        Assert.AreEqual(1d, ease.Ease(1.2d), 0d);
    }

    [TestMethod]
    public void SmoothSpringEasingDrivesAFromToAnimationToTheTarget()
    {
        var owner = new NumberOwner
        {
            Value = 0d
        };
        var target = CreateTarget(owner);
        var ease = new SmoothSpringEasing();
        var animation = new DoubleFromToAnimation
        {
            From = 0d,
            HasFrom = true,
            To = 160d,
            Duration = TimeSpan.FromMilliseconds(260),
            Easing = ease
        };

        var samples = new List<double>();
        RunFrames(animation, target, (_, _) => samples.Add(owner.Value));

        // 不仅终点正确：整条轨迹必须逐帧符合弹簧曲线，中途越过目标约 5% 再回落，而不是线性爬到 160。
        Assert.HasCount(animation.TotalFrames, samples);
        Assert.AreEqual(160d, owner.Value, 1e-6d);
        var peakIndex = 0;
        for (var i = 1; i < samples.Count; i++)
            if (samples[i] > samples[peakIndex])
                peakIndex = i;
        Assert.IsGreaterThan(
            160d * 1.03d,
            samples[peakIndex],
            $"中途应明显越过目标，实际峰值 {samples[peakIndex]:0.0000}");
        Assert.IsLessThanOrEqualTo(
            160d * SmoothSpringEasing.DefaultOvershootFactor,
            samples[peakIndex],
            $"峰值不应越过预留上限，实际 {samples[peakIndex]:0.0000}");
        var expectedPeakIndex = (int)Math.Round(0.56d * (animation.TotalFrames - 1));
        Assert.IsLessThanOrEqualTo(
            1,
            Math.Abs(peakIndex - expectedPeakIndex),
            $"峰值应出现在约 56% 进度处，实际第 {peakIndex}/{animation.TotalFrames - 1} 帧");
        for (var i = 1; i < samples.Count; i++)
        {
            var expected = 160d * ease.Ease(i / (double)(animation.TotalFrames - 1));
            Assert.AreEqual(expected, samples[i], 1e-6d, $"第 {i} 帧应等于弹簧曲线在对应进度处的取值");
        }

        // 峰值之后持续向终点回落，末帧收回到 160。
        for (var i = peakIndex + 1; i < samples.Count; i++)
            Assert.IsLessThan(samples[i - 1] + 1e-9d, samples[i], $"峰值后第 {i} 帧不应再上升");
        Assert.IsGreaterThan(160d, samples[^2], "倒数第二帧应仍略高于目标，随后在末帧收回");
    }

    [TestMethod]
    public void SmoothSpringEasingStaysFiniteForExtremeButValidParameters()
    {
        // 全部参数都是正的有限值，构造函数必须接受，且任意进度下的缓动值、任意时刻的物理位移都必须是有限数。
        var cases = new (double Damping, double AngularFrequency, double Duration)[]
        {
            (1e10d, 30d, 0.26d),
            (1e200d, 30d, 0.26d),
            (double.MaxValue, 30d, 0.26d),
            (double.MaxValue, 1e300d, 0.26d),
            (double.MaxValue, 30d, 1e-300d),
            (0.69d, 1e200d, 1e200d),
            (0.69d, 1e200d, 1d),
            (1e200d, 1e200d, 1d),
            (10d, 1e-200d, 0.26d),
            (0.69d, 30d, 1e-12d),
            (0.69d, 30d, 1e-100d),
            (1e-200d, 1e-200d, 1e-200d),
            (1.2d, 1e-200d, 0.26d),
            (1e10d, 30d, 1e-200d),
            (1e10d, 1e-8d, 1d),
            (1d, 30d, 1e300d),
            (0.69d, 30d, 1e300d),
            (2.5d, 30d, 1e300d),
            (1e-300d, 30d, 0.26d),
            (1e-300d, 1e300d, 1d)
        };

        foreach (var (damping, angularFrequency, duration) in cases)
        {
            var ease = new SmoothSpringEasing(damping, angularFrequency, duration);
            Assert.AreEqual(0d, ease.Ease(0d), 0d);
            Assert.AreEqual(1d, ease.Ease(1d), 0d);
            for (var i = 1; i < 100; i++)
            {
                var progress = i / 100d;
                var value = ease.Ease(progress);
                var raw = ease.EvaluateAt(progress * duration);
                Assert.IsTrue(
                    double.IsFinite(value),
                    $"ζ={damping:G6} ω={angularFrequency:G6} T={duration:G6} 在进度 {progress:0.00} 处缓动值非有限：{value}");
                Assert.IsTrue(
                    double.IsFinite(raw),
                    $"ζ={damping:G6} ω={angularFrequency:G6} T={duration:G6} 在进度 {progress:0.00} 处位移非有限：{raw}");
            }

            Assert.IsTrue(double.IsFinite(ease.EvaluateAt(duration)));
            Assert.AreEqual(0d, ease.EvaluateAt(0d), 0d);
        }

        // 极大阻尼比在可见时长内物理上已无回弹，退化为匀速直达；不应出现 NaN 或全程卡在 0。
        foreach (var damping in new[]
                 {
                     1e10d,
                     1e200d,
                     double.MaxValue
                 })
        {
            var ease = new SmoothSpringEasing(damping);
            for (var i = 1; i < 100; i++)
            {
                var progress = i / 100d;
                Assert.AreEqual(progress, ease.Ease(progress), 1e-6d, $"ζ={damping:G6} 应退化为线性进度");
            }
        }

        // 时长极短时位移按 ½(ωT)²·p² 归一化，缓动应趋于二次曲线 p²，而不是 0/0。
        foreach (var duration in new[]
                 {
                     1e-12d,
                     1e-100d
                 })
        {
            var ease = new SmoothSpringEasing(durationSeconds: duration);
            for (var i = 1; i < 100; i++)
            {
                var progress = i / 100d;
                Assert.AreEqual(
                    progress * progress,
                    ease.Ease(progress),
                    1e-3d,
                    $"T={duration:G3} 应趋于 p²");
            }
        }

        // 阻尼比极大且时间极短（指数都来不及明显变化）同样退化为有限、单调的曲线。
        var stiff = new SmoothSpringEasing(1e10d, 30d, 1e-200d);
        Assert.AreEqual(0.25d, stiff.Ease(0.5d), 1e-3d);
        Assert.IsTrue(stiff.Ease(0.5d) is > 0d and < 1d);

        // 寻常参数的结果不受稳定化改写影响：仍与解析解一致（含回弹与单调过阻尼）。
        var spring = new SmoothSpringEasing();
        Assert.IsGreaterThan(1.05d, spring.Ease(0.145d / 0.26d), "默认弹簧仍应越过终点约 5%");
        Assert.IsTrue(new SmoothSpringEasing(2.5d).Ease(0.5d) is > 0d and < 1d);
        Assert.IsGreaterThan(1d, new SmoothSpringEasing(0.1d).Ease(0.5d), "轻阻尼仍应明显回弹");
    }

    private sealed class SynchronousUiAccessProvider : IUiAccessProvider
    {
        public bool CheckAccess()
        {
            return true;
        }

        public void Invoke(Action action)
        {
            action();
        }

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            return Task.FromResult(func());
        }

        public Task InvokeAsync(Func<Task> func)
        {
            return func();
        }

        public Task<T> InvokeAsync<T>(Func<Task<T>> func)
        {
            return func();
        }

        public event EventHandler? FrameTick
        {
            add { }
            remove { }
        }
    }

    private sealed class NumberOwner
    {
        public double Value { get; set; }
    }
}