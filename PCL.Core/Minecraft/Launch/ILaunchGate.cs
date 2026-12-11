namespace PCL.Core.Minecraft.Launch;

/// <summary>启动前的策略检查和启动后的界面通知。</summary>
public interface ILaunchGate
{
    LaunchRequest? Prepare(LaunchRequest request);

    void OnStarted(LaunchSession session);
}

public sealed class NullLaunchGate : ILaunchGate
{
    public LaunchRequest? Prepare(LaunchRequest request)
    {
        return request;
    }

    public void OnStarted(LaunchSession session)
    {
    }
}