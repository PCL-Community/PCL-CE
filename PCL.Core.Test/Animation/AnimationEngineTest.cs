using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Easings;
using PCL.Core.UI.Animation.UIAccessProvider;

namespace PCL.Core.Test.Animation;

[TestClass]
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

    private static ClrAnimatable<NumberOwner, double> CreateTarget(NumberOwner owner)
    {
        return new ClrAnimatable<NumberOwner, double>(
            owner,
            static value => value.Value,
            static (value, next) => value.Value = next);
    }

    private static void RunFrames(
        FromToAnimationBase<double> animation,
        IAnimatable target)
    {
        animation.PrepareForTest(target);
        for (var frameIndex = 0; frameIndex < animation.TotalFrames; frameIndex++)
        {
            animation.CurrentFrame = frameIndex;
            var frame = animation.ComputeNextFrame(target);
            Assert.IsNotNull(frame);
            frame.GetAction()();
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
        foreach (var progress in new[] { 0d, 0.1d, 0.25d, 0.5d, 0.75d, 0.9d, 1d })
            Assert.AreEqual(progress, linear.Ease(progress), 1e-6d);
        // 控制点可以越过终值：先冲高再回落。
        var overshoot = new CubicBezierEasing(0.2d, 1.6d, 0.4d, 0.9d);
        Assert.AreEqual(0d, overshoot.Ease(0d), 0d);
        Assert.AreEqual(1d, overshoot.Ease(1d), 0d);
        Assert.IsTrue(overshoot.Ease(0.3d) > 1d);
    }

    [TestMethod]
    public void CubicBezierEasingRejectsOutOfRangeControlPoints()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CubicBezierEasing(-0.01d, 0d, 0.5d, 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CubicBezierEasing(0.5d, 0d, 1.01d, 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CubicBezierEasing(0.5d, double.NaN, 0.5d, 1d));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CubicBezierEasing(0.5d, 0d, 0.5d, double.PositiveInfinity));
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
        Assert.AreEqual(TimeSpan.FromMilliseconds(200), AnimationService.ScaleDuration(fast.Duration));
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
        DoubleFromToAnimation Create() => new()
        {
            From = 0d,
            HasFrom = true,
            To = 10d,
            Duration = TimeSpan.FromMilliseconds(400),
            Easing = new LinearEasing()
        };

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

    private sealed class SynchronousUiAccessProvider : IUiAccessProvider
    {
        public bool CheckAccess() => true;

        public void Invoke(Action action) => action();

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());

        public Task InvokeAsync(Func<Task> func) => func();

        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => func();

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
