using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PCL.Core.App.IoC;
using PCL.Core.Platform;
using PCL.Core.Updates;
using PCL.Core.Utils.Exts;

namespace PCL.Core.App.Essentials;

[LifecycleService(LifecycleState.BeforeLoading)]
public sealed class UpdateService : GeneralService
{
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
                _TryDeleteFileOrDirectory(toDelete);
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

            _WaitForOldProcessExit(job.OldProcessId);

            Context.Debug($"正在应用更新（mode={job.InstallMode}, target={job.TargetPath}）");
            var ex = UpdateHelper.ApplyJob(job);
            if (ex is null)
                Context.Info("更新文件替换完成");
            else
                Context.Error("替换更新文件出错，已执行回滚", ex);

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
            _WaitForOldProcessExit(oldProcessId);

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

    private static void _WaitForOldProcessExit(int oldProcessId)
    {
        if (oldProcessId <= 0)
            return;

        Context.Debug($"等待旧版本进程退出（PID={oldProcessId}）");
        try
        {
            using var oldProcess = Process.GetProcessById(oldProcessId);
            if (!oldProcess.WaitForExit(15_000))
                Context.Warn($"等待旧进程 {oldProcessId} 退出超时，继续尝试替换");
        }
        catch
        {
            // 进程已退出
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

    private static void _CleanupDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (Directory.Exists(path))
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

    private static void _TryDeleteFileOrDirectory(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
            else if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // ignored
        }
    }
}