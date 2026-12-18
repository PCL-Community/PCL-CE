using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Watcher;

namespace PCL;

/// <summary>把启动期间的崩溃转交给崩溃分析服务。</summary>
public sealed class LaunchCrashHandler : ILaunchCrashHandler
{
    public void Handle(
        LaunchSession session,
        MinecraftInstance instance,
        GameSessionCrashedEventArgs args)
    {
        var pid = args.Session.ProcessId;
        _ = Task.Run(async () =>
        {
            try
            {
                await args.Session.WaitForCrashOutputAsync().ConfigureAwait(false);
                if (Config.Launch.DisableCrashAnalysis)
                {
                    if (!(await session.Completion.ConfigureAwait(false)).Success)
                        LogWrapper.Error("Launch", "Minecraft 启动失败或崩溃");
                    return;
                }

                var analysis = CrashAnalysisService.Current
                    ?? throw new InvalidOperationException("崩溃分析服务不可用");
                var launcherLog = LogWrapper.CurrentLogger.CurrentLogFiles.LastOrDefault()
                    ?? Path.Combine(Paths.Data, "Log", "latest.log");
                var launch = new CrashLaunchInfo(
                    args.Session.StartedAt,
                    session.Credential?.Type ?? "",
                    session.Java?.Installation.ToDetailedString() ?? "",
                    instance.GameDirectory,
                    session.MaxHeapArgument ?? "",
                    args.Session.ExitCode ?? args.ExitCode);

                LauncherCommon.Log($"[{pid}] {Lang.Text("Watcher.Crash.AnalysisStart")}");
                analysis.Analyze(
                    pid,
                    instance,
                    launch,
                    args.Session.RecentLog,
                    [
                        Path.Combine(instance.Directory, $"{instance.Name}.json"),
                        launcherLog,
                        LaunchPaths.LatestScriptPath
                    ]);
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "Launch", "Minecraft 崩溃，自动分析失败");
            }
        });
    }
}