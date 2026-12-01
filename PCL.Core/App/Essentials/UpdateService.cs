using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using PCL.Core.App.IoC;
using PCL.Core.IO;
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
        if (args is not ["update", _, _, _, _])
        {
            switch (args)
            {
                case ["update_finished", _]:
                {
                    if (!_TryGetUpdatePath(args[1], out var toDelete)
                        || !File.Exists(toDelete))
                    {
                        Context.Warn("拒绝删除更新目录之外的文件");
                        break;
                    }

                    _TryDeleteWithRetry(toDelete);
                    _DeleteStateFile();
                    _CleanupStaleBackups();
                    Context.Debug("更新来源文件已删除");
                    break;
                }
                case ["update_failed", _]:
                {
                    var reason = args[1];
                    Context.Error(
                        $"更新失败: {reason}\n你可以手动将 exe 文件替换为 PCL CE 目录中的新版本"
                        + $"或再次尝试更新，若再次尝试仍然失败，请尽快反馈这个问题");
                    break;
                }
                default: Context.Debug("无更新任务"); break;
            }

            Context.DeclareStopped();
            return;
        }

        try
        {
            Context.Info("开始更新");
            Lifecycle.PendingLogDirectory = Path.Combine(Paths.Data, "Log");
            Lifecycle.PendingLogFileName = "LastPending_Update.log";

            var oldProcessId = args[1].Convert<int>();
            Context.Debug($"旧版本进程 ID: {oldProcessId}");

            var target = Path.GetFullPath(args[2]);
            var source = Path.GetFullPath(args[3]);
            var expectedTarget = _GetProcessPath(oldProcessId);
            if (string.IsNullOrWhiteSpace(expectedTarget))
            {
                Context.Error("无法确认旧启动器进程路径，拒绝更新");
                Context.RequestExit();
                return;
            }

            if (!Files.ArePathsEqual(target, expectedTarget))
            {
                Context.Error("更新目标不是当前启动器，拒绝更新");
                Context.RequestExit();
                return;
            }

            if (!_IsInsideUpdateDirectory(source) || !File.Exists(source))
            {
                Context.Error("更新来源不在更新临时目录，拒绝更新");
                Context.RequestExit();
                return;
            }

            try
            {
                var oldProcess = Process.GetProcessById(oldProcessId);
                Context.Debug("正在等待旧版本进程退出");
                oldProcess.WaitForExit();
                Context.Trace("旧版本进程已退出");
            }
            catch
            {
                // 旧进程可能已经退出；目标路径和来源路径已经验证。
            }

            Context.Debug("正在替换文件");
            Context.Trace($"目标: {target}");
            Context.Trace($"来源: {source}");
            var ex = UpdateHelper.Replace(source, target);
            if (ex is null)
            {
                _DeleteStateFile();
                Context.Trace("替换完成");
            }
            else
            {
                Context.Error("替换文件出错", ex);
            }

            var restart = args[4].Convert<bool>();
            if (restart)
            {
                var restartArgs = ex is null
                    ? $"finished \"{source}\""
                    : $"failed \"{ex.Message}\"";
                restartArgs = $"update_{restartArgs}";
                Context.Debug($"重启中，使用参数: {restartArgs}");
                Process.Start(target, restartArgs);
            }
        }
        catch (Exception ex)
        {
            Context.Error("更新过程出错", ex);
        }

        Context.RequestExit();
    }

    private static bool _IsInsideUpdateDirectory(string path)
    {
        return Files.IsPathWithinDirectory(
            path,
            Path.Combine(Paths.Temp, "Update"));
    }

    private static bool _TryGetUpdatePath(string value, out string path)
    {
        try
        {
            path = Path.GetFullPath(value);
            return _IsInsideUpdateDirectory(path);
        }
        catch
        {
            path = string.Empty;
            return false;
        }
    }

    private static string? _GetProcessPath(int processId)
    {
        if (processId <= 0) return null;

        try
        {
            using var process = Process.GetProcessById(processId);
            var path = process.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(path))
                return path;
        }
        catch
        {
            // 继续尝试 /proc。
        }

        try
        {
            var procPath = $"/proc/{processId}/exe";
            var target = new FileInfo(procPath).ResolveLinkTarget(true);
            return target?.FullName;
        }
        catch
        {
            return null;
        }
    }

    private static void _TryDeleteWithRetry(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(200 * (attempt + 1));
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(200 * (attempt + 1));
            }
    }

    private static void _DeleteStateFile()
    {
        FileUpdateStateStore.ClearDefault();
    }

    private static void _CleanupStaleBackups()
    {
        try
        {
            var executable = Basics.ExecutablePath;
            var directory = Path.GetDirectoryName(executable);
            if (string.IsNullOrEmpty(directory))
                return;

            foreach (
                var backup in Directory.EnumerateFiles(
                    directory,
                    Path.GetFileName(executable) + ".bak.*"))
                try
                {
                    File.Delete(backup);
                }
                catch
                {
                    // ignored
                }
        }
        catch
        {
            // ignored
        }
    }
}