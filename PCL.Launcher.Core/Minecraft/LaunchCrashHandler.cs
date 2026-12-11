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
        if (Config.Launch.DisableCrashAnalysis) return;

        LauncherCommon.RunInNewThread(
            () =>
            {
                try
                {
                    var launcherLog = LogWrapper.CurrentLogger.CurrentLogFiles.LastOrDefault()
                        ?? Path.Combine(Paths.Data, "Log", "latest.log");
                    var outputPaths = new List<string>
                    {
                        Path.Combine(instance.Directory, $"{instance.Name}.json"),
                        launcherLog,
                        LaunchPaths.LatestScriptPath
                    };

                    LauncherCommon.Log(
                        $"[{args.Session.ProcessId}] {Lang.Text("Watcher.Crash.AnalysisStart")}");
                    CrashAnalysisService.Current?.Analyze(
                        args.Session.ProcessId,
                        instance,
                        instance.WorkingDirectory,
                        [.. args.RecentLog],
                        outputPaths);
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(
                        ex,
                        "启动 Minecraft 崩溃分析失败",
                        LauncherLogLevel.Hint);
                }
            },
            "Crash Analyzer");
    }
}