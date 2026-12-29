using System.Diagnostics;
using PCL.Core.UI.Animation.Animatable;

namespace PCL.Core.UI.Animation.Core;

/// <summary>同时执行的动画集合。</summary>
public sealed class ParallelAnimationGroup : AnimationGroup
{
    private TaskCompletionSource? _cancelTcs;

    public override async Task<IAnimation> RunAsync(IAnimatable target)
    {
        Status = AnimationStatus.Running;
        _cancelTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AnimationService.RegisterAnimation(this);

        try
        {
            var children = Children.ToArray();
            var startStamp = Stopwatch.GetTimestamp();
            var activeDuration = TimeSpan.Zero;
            foreach (var child in children)
                if (child is IClockSampledAnimation sampled
                    && sampled.Delay <= TimeSpan.Zero
                    && sampled.Duration > activeDuration)
                    activeDuration = sampled.Duration;

            var pending = new Task[children.Length];
            for (var i = 0; i < children.Length; i++)
            {
                if (Status == AnimationStatus.Canceled) return this;
                pending[i] = StartChild(children[i], target, startStamp, activeDuration);
            }

            var completion = pending.Length == 1 ? pending[0] : Task.WhenAll(pending);
            if (!completion.IsCompleted)
                await Task.WhenAny(completion, _cancelTcs.Task);
        }
        finally
        {
            if (Status != AnimationStatus.Canceled) Status = AnimationStatus.Completed;
            _cancelTcs = null;
            AnimationService.Enqueue(this, target);
        }

        return this;
    }

    public override void Cancel()
    {
        base.Cancel();
        _cancelTcs?.TrySetResult();
    }

    public override IAnimation RunFireAndForget(IAnimatable target)
    {
        AnimationTaskObserver.Observe(RunAsync(target), "执行并行动画组失败");
        return this;
    }
}