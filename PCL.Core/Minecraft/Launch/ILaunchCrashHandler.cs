using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Watcher;

namespace PCL.Core.Minecraft.Launch;

/// <summary>把启动监视器报告的游戏崩溃转交给应用层分析。</summary>
public interface ILaunchCrashHandler
{
    void Handle(
        LaunchSession session,
        MinecraftInstance instance,
        GameSessionCrashedEventArgs args);
}

public sealed class NullLaunchCrashHandler : ILaunchCrashHandler
{
    public void Handle(
        LaunchSession session,
        MinecraftInstance instance,
        GameSessionCrashedEventArgs args)
    {
    }
}