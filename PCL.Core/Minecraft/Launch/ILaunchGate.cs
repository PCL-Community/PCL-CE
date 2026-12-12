using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.Launch;

/// <summary>启动前的策略检查和启动后的界面通知。</summary>
public interface ILaunchGate
{
    Task<LaunchRequest?> PrepareAsync(
        LaunchRequest request,
        CancellationToken cancellationToken);

    void OnStarted(LaunchSession session);
}

public sealed class NullLaunchGate : ILaunchGate
{
    public Task<LaunchRequest?> PrepareAsync(
        LaunchRequest request,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<LaunchRequest?>(request);
    }

    public void OnStarted(LaunchSession session)
    {
    }
}