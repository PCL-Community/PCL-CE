using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PCL.Core.App.IoC;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.Updates;
using PCL.Core.Utils.Exts;

namespace PCL.Core.App.Essentials;

[LifecycleService(LifecycleState.BeforeLoading)]
public sealed class UpdateService : GeneralService
{
    private const string CompletedJob = "update-completed.json";
    internal const string FailedJob = "update-failed.json";
    private static LifecycleContext? _context;

    private UpdateService() : base("update", "更新", false)
    {
        _context = ServiceContext;
    }

    private static LifecycleContext Context => _context!;

    public override void Start()
    {
        var args = Basics.CommandLineArguments;

        switch (args)
        {
            case ["--apply-update", var jobPath]:
                _RunJobUpdate(jobPath);
                return;

            case ["--update-cleanup", var stagingRoot]:
                _CleanupDirectory(stagingRoot);
                Context.DeclareStopped();
                return;

            case ["--update-failed", var reason]:
                Context.Error($"更新失败：{reason}");
                Context.DeclareStopped();
                return;

            // 向后兼容旧版 5 参数单文件更新协议
            case ["update", _, _, _, _]:
                _RunLegacySingleFileUpdate(args);
                return;

            case ["update_finished", var toDelete]:
                _TryDeleteFile(toDelete);
                Context.Debug("更新来源文件已删除");
                Context.DeclareStopped();
                return;

            case ["update_failed", var legacyReason]:
                Context.Error($"更新失败：{legacyReason}");
                Context.DeclareStopped();
                return;

            default:
                Context.Debug("无更新任务");
                Context.DeclareStopped();
                return;
        }
    }

    private static void _RunJobUpdate(string jobPath)
    {
        try
        {
            Context.Info("开始执行跨平台更新作业");
            Lifecycle.PendingLogDirectory = Path.Combine(Paths.Data, "Log");
            Lifecycle.PendingLogFileName = "LastPending_Update.log";

            if (!File.Exists(jobPath))
                throw new FileNotFoundException("找不到更新作业描述文件", jobPath);

            var job = JsonSerializer.Deserialize<UpdateJobManifest>(File.ReadAllText(jobPath))
                ?? throw new InvalidDataException("无法解析更新作业描述文件");

            WaitForOldProcessExit(job.OldProcessId);

            Context.Debug($"正在应用更新（mode={job.InstallMode}, target={job.TargetPath}）");
            var ex = UpdateHelper.ApplyJob(job);
            MarkUpdateResult(jobPath, Path.Combine(Paths.Temp, "Update"), ex is null);
            if (ex is null)
                Context.Info("更新文件替换完成");
            else
                Context.Error("替换更新文件出错", ex);

            if (job.Restart)
            {
                var relaunchTarget = !string.IsNullOrWhiteSpace(job.RelaunchPath)
                    ? job.RelaunchPath
                    : job.TargetPath;
                var launchArgs = ex is null
                    ? new[]
                    {
                        "--update-cleanup",
                        job.StagingRoot
                    }
                    : new[]
                    {
                        "--update-failed",
                        ex.Message
                    };

                _LaunchAfterUpdate(relaunchTarget, job.InstallMode, launchArgs);
            }
        }
        catch (Exception ex)
        {
            MarkUpdateResult(jobPath, Path.Combine(Paths.Temp, "Update"), false);
            Context.Error("更新过程出错", ex);
        }

        Context.RequestExit();
    }

    private static void _RunLegacySingleFileUpdate(string[] args)
    {
        try
        {
            Context.Info("开始更新（兼容模式）");
            Lifecycle.PendingLogDirectory = Path.Combine(Paths.Data, "Log");
            Lifecycle.PendingLogFileName = "LastPending_Update.log";

            var oldProcessId = args[1].Convert<int>();
            WaitForOldProcessExit(oldProcessId);

            var target = args[2];
            var source = args[3];
            var ex = UpdateHelper.ReplaceSingleFile(source, target);
            if (ex is null) Context.Trace("替换完成");
            else Context.Error("替换文件出错", ex);

            var restart = args[4].Convert<bool>();
            if (restart)
            {
                var launchArgs = ex is null
                    ? new[]
                    {
                        "update_finished",
                        source
                    }
                    : new[]
                    {
                        "update_failed",
                        ex.Message
                    };
                _LaunchAfterUpdate(target, nameof(UpdateInstallMode.SingleFile), launchArgs);
            }
        }
        catch (Exception ex)
        {
            Context.Error("更新过程出错", ex);
        }

        Context.RequestExit();
    }

    internal static void WaitForOldProcessExit(int oldProcessId, int timeoutMilliseconds = 15_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(oldProcessId);
        Process oldProcess;
        try
        {
            oldProcess = Process.GetProcessById(oldProcessId);
        }
        catch (ArgumentException)
        {
            return;
        }

        using (oldProcess)
        {
            if (!oldProcess.WaitForExit(timeoutMilliseconds))
                throw new TimeoutException($"等待旧进程 {oldProcessId} 退出超时，已取消更新");
        }
    }

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsMacOS),
        "独立更新进程仅在 macOS 上通过 open 重启应用包。")]
    private static void _LaunchAfterUpdate(
        string targetPath,
        string installMode,
        string[] arguments)
    {
        try
        {
            if (OperatingSystem.IsMacOS()
                && string.Equals(
                    installMode,
                    nameof(UpdateInstallMode.MacAppBundle),
                    StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(targetPath)
                && targetPath.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                var macInfo = new ProcessStartInfo("open")
                {
                    UseShellExecute = false
                };
                macInfo.ArgumentList.Add("-n");
                macInfo.ArgumentList.Add(targetPath);
                if (arguments.Length > 0)
                {
                    macInfo.ArgumentList.Add("--args");
                    foreach (var arg in arguments)
                        macInfo.ArgumentList.Add(arg);
                }

                Process.Start(macInfo);
                return;
            }

            var info = new ProcessStartInfo(targetPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(targetPath) ?? AppContext.BaseDirectory
            };
            foreach (var arg in arguments)
                info.ArgumentList.Add(arg);

            Process.Start(info);
        }
        catch (Exception ex)
        {
            Context.Error($"更新后重启目标进程失败：{targetPath}", ex);
        }
    }

    internal static void MarkUpdateResult(string jobPath, string stagingParent, bool succeeded)
    {
        if (Path.GetFileName(jobPath) != "update-job.json"
            || Path.GetDirectoryName(jobPath) is not { } root
            || !UpdateEngine.IsStagingDirectory(root, stagingParent))
            return;

        try
        {
            File.Move(jobPath, Path.Combine(root, succeeded ? CompletedJob : FailedJob), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWrapper.Debug(ex, "Update", "记录更新结果失败");
        }
    }

    internal static void CleanupCompletedUpdates(string stagingParent)
    {
        if (!Directory.Exists(stagingParent)) return;
        try
        {
            foreach (var root in Directory.EnumerateDirectories(stagingParent))
            {
                if (!File.Exists(Path.Combine(root, CompletedJob))
                    || !UpdateEngine.IsStagingDirectory(root, stagingParent))
                    continue;
                try
                {
                    Directory.Delete(root, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LogWrapper.Debug(ex, "Update", "清理已安装更新失败");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWrapper.Debug(ex, "Update", "读取更新暂存目录失败");
        }
    }

    private static void _CleanupDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (UpdateEngine.IsStagingDirectory(path, Path.Combine(Paths.Temp, "Update"))
                && File.Exists(Path.Combine(path, CompletedJob)))
            {
                Directory.Delete(path, true);
                Context.Debug($"已清理更新暂存目录：{path}");
            }
        }
        catch (Exception ex)
        {
            Context.Warn($"清理更新暂存目录失败：{ex.Message}");
        }
    }

    private static void _TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // ignored
        }
    }
}