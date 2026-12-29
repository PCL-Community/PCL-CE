using System;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.IoC;
using PCL.Core.App.Media;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Platform;

namespace PCL.Core.UI.Game.Launch;

/// <summary>启动完成后的应用级动作：音乐、启动器可见性与启动计数。</summary>
public sealed class LaunchHookService : ILaunchHook
{
    public ValueTask OnProcessStartedAsync(LaunchSession session, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;

    public ValueTask OnWindowReadyAsync(LaunchSession session, CancellationToken cancellationToken)
    {
        if (session.Request.ExportScriptPath is null)
        {
            _ApplyMusic();
            _ApplyVisibility();
            _ApplyCounters(session);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask OnCompletedAsync(
        LaunchSession session,
        LaunchResult result,
        CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;

    private static void _ApplyMusic()
    {
        var service = MediaService.Current;
        if (service is null) return;
        var dispatcher = ApplicationRuntime.GetService<IUiDispatcher>();
        void Apply()
        {
            if (Config.Preference.Music.StopInGame)
                service.PauseMusic();
            else if (Config.Preference.Music.StartInGame)
                service.ResumeMusic();
        }

        if (dispatcher is null || dispatcher.CheckAccess()) Apply();
        else dispatcher.Post(Apply);
    }

    private static void _ApplyVisibility()
    {
        var host = ApplicationRuntime.GetService<IApplicationHost>() ?? Lifecycle.CurrentApplication;
        var dispatcher = ApplicationRuntime.GetService<IUiDispatcher>();
        void Apply()
        {
            var window = host?.MainWindow;
            switch (Config.Launch.LauncherVisibility)
            {
                case LauncherVisibility.ExitImmediately:
                    host?.Shutdown();
                    break;
                case LauncherVisibility.HideAndExit:
                case LauncherVisibility.HideAndReopen:
                    window?.Hide();
                    break;
                case LauncherVisibility.MinimizeAndReopen:
                    window?.Minimize();
                    break;
            }
        }

        if (dispatcher is null || dispatcher.CheckAccess()) Apply();
        else dispatcher.Post(Apply);
    }

    private static void _ApplyCounters(LaunchSession session)
    {
        States.System.LaunchCount += 1;
        if (session.Instance is { } instance)
            States.Instance.LaunchCount[instance.Directory] += 1;
    }
}
