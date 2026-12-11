using PCL.Core.Minecraft.Launch;

namespace PCL.Services;

/// <summary>统一处理启动策略、区域限制和启动页通知。</summary>
public sealed class LaunchGate(ILaunchPageHost pageHost) : ILaunchGate
{
    public async Task<LaunchRequest?> PrepareAsync(
        LaunchRequest request,
        CancellationToken cancellationToken)
    {
        var overrides = await Task
            .Run(
                () => LaunchPolicy.Run(request.Overrides),
                cancellationToken)
            .ConfigureAwait(false);
        if (overrides is null) return null;

        request = request with
        {
            Overrides = overrides
        };
        if (!RestrictedFeatures.IsRestricted) return request;

        var instance = new MinecraftInstance(
            request.InstanceDirectory,
            request.GameDirectory,
            request.Isolation);
        if (!GameDownload.McClientFilesAvailableLocally(instance))
        {
            RestrictedFeatures.Check("minecraft-launch-missing-files");
            return null;
        }

        return request with
        {
            Overrides = overrides with
            {
                SkipFileProvisioning = true
            }
        };
    }

    public void OnStarted(LaunchSession session)
    {
        pageHost.ShowLaunching();
        pageHost.ClearLaunchLog();
        session.Log += (_, args) => pageHost.AppendLaunchLog(
            $"\r\n[{DateTime.Now:HH:mm:ss}] {args.Message}");
    }
}