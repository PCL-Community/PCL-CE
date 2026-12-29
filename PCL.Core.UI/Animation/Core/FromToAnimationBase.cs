using System.Diagnostics;
using PCL.Core.Logging;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Easings;
using PCL.Core.UI.Animation.ValueProcessor;

namespace PCL.Core.UI.Animation.Core;

internal interface IClockSampledAnimation
{
    bool IsClockFinished { get; }
    TimeSpan Duration { get; }
    TimeSpan Delay { get; }
    IAnimation RunInParallel(IAnimatable target, long startStamp, TimeSpan activeDuration);
    bool SampleClock(long now);
}

public class FromToAnimationBase<T> : AnimationBase, IFromToAnimation, IClockSampledAnimation
{
    private bool _clockArmed;
    private double _clockSpanSeconds;
    private long _clockStartStamp;
    private int _currentFrame;
    private long? _frameStamp;
    private bool _hasPreviousValue;
    private T? _previousValue;
    private T? _startValue;

    public IEasing Easing { get; set; } = LinearEasing.Shared;
    public T From { get; set; } = default!;
    public bool HasFrom { get; set; }
    public T? To { get; set; }
    public AnimationValueType ValueType { get; set; } = AnimationValueType.Absolute;
    public T? CurrentValue { get; internal set; }

    internal bool IsClockFinished { get; private set; }

    /// <summary>
    /// 按当前驱动方式判断本次动画是否已经走完整个时长。带过冲的缓动（如弹簧）在中途可能返回大于 1 的进度，
    /// 因此需要判断“动画是否结束”时应使用本属性，而不是比较缓动采样值是否达到 1。 时钟驱动时只认墙钟是否到站；逐帧手动驱动时到达最后一帧即视为结束。
    /// </summary>
    protected bool IsSampledProgressFinished =>
        _clockArmed ? IsClockFinished : CurrentFrame >= TotalFrames - 1;

    public TimeSpan Duration { get; set; }
    public TimeSpan Delay { get; set; }

    bool IClockSampledAnimation.SampleClock(long now)
    {
        ArmClock(now);
        _frameStamp = now;
        return now >= _clockStartStamp;
    }

    bool IClockSampledAnimation.IsClockFinished => IsClockFinished;

    IAnimation IClockSampledAnimation.RunInParallel(
        IAnimatable target,
        long startStamp,
        TimeSpan activeDuration)
    {
        return RunInParallel(target, startStamp, activeDuration);
    }

    object? IFromToAnimation.CurrentValue
    {
        get => CurrentValue;
        set
        {
            if (value is not T typed)
                throw new InvalidCastException($"无法将 {value!.GetType()} 转换为 {typeof(T)}");
            CurrentValue = typed;
        }
    }

    public int TotalFrames { get; private set; }

    public override int CurrentFrame
    {
        get => Interlocked.CompareExchange(ref _currentFrame, 0, 0);
        set => Interlocked.Exchange(ref _currentFrame, value);
    }


    public override Task<IAnimation> RunAsync(IAnimatable target)
    {
        var actualTarget = Target ?? target;
        var clone = Prepare(actualTarget);
        return clone.Status == AnimationStatus.Completed
            ? Task.FromResult<IAnimation>(clone)
            : RunDelayedAsync(clone, actualTarget);
    }

    public override IAnimation RunFireAndForget(IAnimatable target)
    {
        return RunInParallel(target, Stopwatch.GetTimestamp(), TimeSpan.Zero);
    }

    public override void Cancel()
    {
        Interlocked.Exchange(ref _currentFrame, TotalFrames);

        Status = AnimationStatus.Canceled;
    }

    public override IAnimationFrame? ComputeNextFrame(IAnimatable target)
    {
        if (_currentFrame < TotalFrames)
        {
            if (ValueType == AnimationValueType.Relative)
            {
                var current = CurrentValue!;
                var previous = _hasPreviousValue ? _previousValue! : From!;
                var delta = ValueProcessorManager.Subtract(current, previous);
                _previousValue = current;
                _hasPreviousValue = true;
                return new FromToAnimationFrame<T>(target, delta, default!, true);
            }

            return new FromToAnimationFrame<T>(
                target,
                ValueProcessorManager.Subtract(CurrentValue!, From!),
                From!);
        }

        Status = AnimationStatus.Completed;
        return null;
    }

    private IAnimation RunInParallel(IAnimatable target, long startStamp, TimeSpan activeDuration)
    {
        try
        {
            var actualTarget = Target ?? target;
            var clone = Prepare(actualTarget);
            if (clone.Status == AnimationStatus.Completed)
                return clone;

            var delay = clone.ArmClockWithDelay(startStamp);
            if (clone.Delay <= activeDuration && string.IsNullOrEmpty(clone.Name))
                delay = TimeSpan.Zero;
            AnimationService.PushAnimationFireAndForget(clone, actualTarget, delay);
            return clone;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Animation", $"启动动画失败：{Name}");
            Status = AnimationStatus.Completed;
            return this;
        }
    }

    internal TimeSpan ArmClockWithDelay(long startStamp)
    {
        var delay = AnimationService.ScaleDuration(Delay);
        ArmClock(startStamp + (long)Math.Round(delay.TotalSeconds * Stopwatch.Frequency));
        return delay;
    }

    internal void ArmClock(long startStamp)
    {
        if (_clockArmed) return;

        _clockArmed = true;
        _clockStartStamp = startStamp;
    }

    /// <summary>
    /// 帧回调驱动时按墙钟进度采样，使任意刷新率下时长不变且每帧都有新值。 未武装时钟时仍按 <see cref="CurrentFrame" />
    /// 逐帧采样，供测试和手动驱动使用。
    /// </summary>
    protected double SampleEasedProgress()
    {
        if (!_clockArmed)
            return Easing.Ease(CurrentFrame, TotalFrames);

        if (IsClockFinished)
            return Easing.Ease(1d);

        if (_clockSpanSeconds <= 0d)
        {
            IsClockFinished = true;
            return Easing.Ease(1d);
        }

        var elapsed = ((_frameStamp ?? Stopwatch.GetTimestamp()) - _clockStartStamp)
            / (double)Stopwatch.Frequency;
        if (elapsed >= _clockSpanSeconds)
        {
            IsClockFinished = true;
            return Easing.Ease(1d);
        }

        return Easing.Ease(elapsed / _clockSpanSeconds);
    }

    private static async Task<IAnimation> RunDelayedAsync(
        FromToAnimationBase<T> animation,
        IAnimatable target)
    {
        var delay = animation.ArmClockWithDelay(Stopwatch.GetTimestamp());
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay);

        if (animation.Status != AnimationStatus.Canceled)
            await AnimationService.PushAnimationAsync(animation, target);

        return animation;
    }

    private FromToAnimationBase<T> Prepare(IAnimatable target)
    {
        AnimationService.EnsureStarted();

        FromToAnimationBase<T>? clone = null;

        if (AnimationService.UiAccessProvider.CheckAccess())
            PrepareOnUi();
        else
            AnimationService.UiAccessProvider.Invoke(PrepareOnUi);

        return clone!;

        void PrepareOnUi()
        {
            _RunCore(target);
            clone = (FromToAnimationBase<T>)MemberwiseClone();

            if (!AnimationService.IsInstant) return;

            var final = ValueType == AnimationValueType.Relative
                ? ValueProcessorManager.Add(_startValue!, To!)
                : To!;
            target.SetValue(final!);
            clone.Status = AnimationStatus.Completed;
            clone.RaiseCompleted();
        }
    }

    internal void PrepareForTest(IAnimatable target)
    {
        _RunCore(target);
    }

    private void _RunCore(IAnimatable target)
    {
        _currentFrame = 0;
        _hasPreviousValue = false;
        _previousValue = default;
        _clockArmed = false;
        IsClockFinished = false;
        _clockSpanSeconds = 0d;
        _clockStartStamp = 0;
        _frameStamp = null;

        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(To);

        var current = target.GetValue();
        _startValue = current is T typed
            ? typed
            : HasFrom
                ? From
                : ValueProcessorManager.DefaultValue<T>();

        if (!HasFrom)
            From = ValueType == AnimationValueType.Relative
                ? ValueProcessorManager.DefaultValue<T>()
                : _startValue;

        // 动画速度是倍率：数值越大越快，实际时长与帧数都按 ScaleDuration 的倒数规则缩放。
        // 在启动时保存快照，播放途中修改速度不会让进度倒退或突然加速。
        var scaledDuration = AnimationService.ScaleDuration(Duration);
        _clockSpanSeconds = scaledDuration.TotalSeconds;
        TotalFrames = Math.Max(
            1,
            (int)Math.Round(_clockSpanSeconds * AnimationService.Fps));

        Status = AnimationStatus.Running;
    }
}