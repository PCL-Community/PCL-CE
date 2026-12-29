using PCL.Core.UI.Animation.Animatable;

namespace PCL.Core.UI.Animation.Core;

/// <summary>按顺序执行的动画集合。</summary>
public sealed class SequentialAnimationGroup : AnimationGroup
{
    private TaskCompletionSource? _cancelTcs;

    public override async Task<IAnimation> RunAsync(IAnimatable target)
    {
        Status = AnimationStatus.Running;
        _cancelTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AnimationService.RegisterAnimation(this);

        try
        {
            foreach (var child in Children.ToArray())
            {
                // 检查取消信号
                if (Status == AnimationStatus.Canceled) break;

                var childWaiter = StartChild(child, target);

                // 等待到当前子动画完成或组被取消
                if (!childWaiter.IsCompleted)
                    await Task.WhenAny(childWaiter, _cancelTcs.Task);

                // 如果是取消触发的醒来，直接跳出循环
                if (Status == AnimationStatus.Canceled) break;
            }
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
        AnimationTaskObserver.Observe(RunAsync(target), "执行串行动画组失败");
        return this;
    }
}