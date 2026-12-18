using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Watcher;
using PCL.Core.Platform;
using PCL.UI;

namespace PCL.Services;

/// <summary>统一处理启动策略、区域限制和启动页通知。</summary>
public sealed class LaunchGate(ILaunchPageHost pageHost) : ILaunchGate
{
    public async Task<LaunchRequest?> PrepareAsync(
        LaunchRequest request,
        CancellationToken cancellationToken)
    {
        if (await Task
                .Run(() => LaunchPolicy.Run(request.Overrides), cancellationToken)
                .ConfigureAwait(false)
            is not { } overrides)
            return null;

        var usesPhysicalPixels = ApplicationRuntime.GetService<IMinecraftPlatformRules>()
            ?.GameWindowUsesPhysicalPixels is true;

        if (request.Settings.GameWindowMode is GameWindowSizeMode.Launcher || usesPhysicalPixels)
            overrides = await Dispatcher.UIThread.InvokeAsync(() =>
                UiInteraction.MainWindow is { } window
                    ? overrides with
                    {
                        LauncherWindowWidth = overrides.LauncherWindowWidth ?? window.Bounds.Width,
                        LauncherWindowHeight =
                        overrides.LauncherWindowHeight ?? window.Bounds.Height,
                        WindowScale = usesPhysicalPixels ? window.RenderScaling : 1d
                    }
                    : overrides);

        if (!RestrictedFeatures.IsRestricted)
            return request with
            {
                Overrides = overrides
            };

        var instance = new MinecraftInstance(
            request.InstanceDirectory,
            request.GameDirectory,
            request.Isolation);

        if (!GameFileProvisioner.IsRendererAvailableLocally(request.Settings)
            || !GameDownload.McClientFilesAvailableLocally(
                instance,
                request.Settings.DisableFileVerification))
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
        _ = _ObserveCompletionAsync(session);
        pageHost.ClearLaunchLog();
        session.Log += (_, args) => pageHost.AppendLaunchLog(
            $"\r\n[{DateTime.Now:HH:mm:ss}] {args.Message}");
    }

    private async Task _ObserveCompletionAsync(LaunchSession session)
    {
        var result = await session.Completion.ConfigureAwait(false);
        if (GameLaunchService.Resolve().Current is { } current && current != session)
            return;

        pageHost.ShowLogin();
        if (result is { Success: false, Cancelled: false, Error: { } error }
            && session.Watcher?.State != GameSessionState.Crashed)
            LogWrapper.Error(error, "Launch", "Minecraft 启动失败");
    }
}