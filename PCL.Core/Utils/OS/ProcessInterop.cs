using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Platform;

namespace PCL.Core.Utils.OS;

public partial class ProcessInterop
{
    [AllowNativeImport("读取 Unix 有效用户 ID 以判断进程权限。")]
    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint _GetEuid();

    /// <summary>
    ///     检查当前程序是否以管理员权限运行。
    /// </summary>
    /// <returns>如果当前用户具有管理员权限，则返回 true；否则返回 false。</returns>
    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "按操作系统检查当前进程的权限。")]
    public static bool IsAdmin()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(
                WindowsBuiltInRole.Administrator);

        // Unix 上没有管理员身份概念，以 root 的 euid 为准
        return _GetEuid() == 0;
    }

    /// <summary>
    ///     获取指定进程 ID 的命令行参数。
    /// </summary>
    /// <param name="processId">进程 ID</param>
    /// <returns>命令行参数文本</returns>
    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "按平台选择读取进程命令行的方式。")]
    [AllowPlatformApi(typeof(OperatingSystem), nameof(OperatingSystem.IsLinux), "按平台选择读取进程命令行的方式。")]
    public static string? GetCommandLine(int processId)
    {
        if (OperatingSystem.IsWindows())
        {
            var query = $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {processId}";
            using var searcher = new ManagementObjectSearcher(query);
            return searcher.Get().GetEnumerator().Current["CommandLine"].ToString();
        }

        // Linux 通过 /proc 暴露的 argv 还原命令行；其他 Unix 平台没有该接口
        if (!OperatingSystem.IsLinux()) return null;
        try
        {
            var cmdlinePath = $"/proc/{processId}/cmdline";
            if (!File.Exists(cmdlinePath)) return null;
            var arguments = Encoding
                .UTF8
                .GetString(File.ReadAllBytes(cmdlinePath))
                .Split('\0', StringSplitOptions.RemoveEmptyEntries);
            return arguments.Length == 0 ? null : string.Join(' ', arguments);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWrapper.Debug("System", $"读取进程 {processId} 命令行失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     从本地可执行文件启动新的进程。
    /// </summary>
    /// <param name="path">可执行文件路径</param>
    /// <param name="arguments">程序参数</param>
    /// <param name="runAsAdmin">指定是否以管理员身份启动该进程</param>
    /// <returns>新的进程实例</returns>
    [AllowPlatformApi(typeof(OperatingSystem), nameof(OperatingSystem.IsWindows), "按平台选择进程启动方式。")]
    public static Process? Start(
        string path,
        string? arguments = null,
        bool runAsAdmin = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            // 非 Windows 的提权由 pkexec 完成；普通启动没有 shell 关联，
            // 可执行程序直接启动，文件、目录与 URL 交给桌面环境打开。
            if (runAsAdmin) return _StartAsAdminUnix(path, arguments);

            if (string.IsNullOrWhiteSpace(arguments)
                && (Directory.Exists(path)
                    || path.Contains("://")
                    || (File.Exists(path) && !_IsExecutable(path))))
            {
                Basics.OpenPath(path);
                return null;
            }

            var directPsi = new ProcessStartInfo(path);
            if (arguments is not null) directPsi.Arguments = arguments;
            return Process.Start(directPsi);
        }

        var psi = new ProcessStartInfo(path);
        if (arguments is not null) psi.Arguments = arguments;
        if (runAsAdmin)
        {
            psi.UseShellExecute = true;
            psi.Verb = "runas";
        }

        if (Directory.Exists(path))
            psi.UseShellExecute = true;

        return Process.Start(psi);
    }

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "在 Unix 上检查文件的执行权限。")]
    private static bool _IsExecutable(string path)
    {
        if (OperatingSystem.IsWindows()) return true;
        try
        {
            return (File.GetUnixFileMode(path)
                    & (UnixFileMode.UserExecute
                        | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherExecute))
                != 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    ///     通过 pkexec 以管理员身份启动可执行文件；未安装 pkexec 时降级返回 <c>null</c>。
    /// </summary>
    private static Process? _StartAsAdminUnix(string path, string? arguments)
    {
        var pkexecPath = _FindExecutableInPath("pkexec");
        if (pkexecPath is null)
        {
            LogWrapper.Warn("System", "当前系统未安装 pkexec，无法以管理员身份启动进程");
            return null;
        }

        if (Directory.Exists(path) || path.Contains("://"))
        {
            LogWrapper.Warn("System", $"pkexec 无法以管理员身份打开目录或链接：{path}");
            return null;
        }

        var startInfo = new ProcessStartInfo(pkexecPath)
        {
            UseShellExecute = false,
            Arguments = string.IsNullOrWhiteSpace(arguments)
                ? _QuoteUnixArgument(Path.GetFullPath(path))
                : $"{_QuoteUnixArgument(Path.GetFullPath(path))} {arguments}"
        };
        try
        {
            return Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "System", "通过 pkexec 启动进程失败");
            return null;
        }
    }

    private static string _QuoteUnixArgument(string argument)
    {
        return argument.Contains(' ') ? $"\"{argument}\"" : argument;
    }

    private static string? _FindExecutableInPath(string fileName)
    {
        var pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathVariable))
            foreach (var directory in pathVariable.Split(
                         Path.PathSeparator,
                         StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(directory, fileName);
                if (File.Exists(candidate) && _IsExecutable(candidate)) return candidate;
            }

        // 部分运行环境（如 systemd 服务）的 PATH 不完整，补充常见目录
        return new[]
            {
                "/usr/bin",
                "/bin",
                "/usr/sbin",
                "/sbin",
                "/usr/local/bin"
            }
            .Select(directory => Path.Combine(directory, fileName))
            .FirstOrDefault(candidate => File.Exists(candidate) && _IsExecutable(candidate));
    }

    /// <summary>
    ///     获取指定进程的可执行文件路径
    /// </summary>
    /// <param name="process">进程实例</param>
    /// <returns>可执行文件路径，若无法获取则为 <c>null</c></returns>
    public static string? GetExecutablePath(Process process)
    {
        try
        {
            var path = process.MainModule?.FileName;
            return path is null ? null : Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    ///     从本地可执行文件以管理员身份启动新的进程。<see cref="Start" /> 的套壳。
    /// </summary>
    /// <param name="path">可执行文件路径</param>
    /// <param name="arguments">程序参数</param>
    /// <returns>新的进程实例</returns>
    public static Process? StartAsAdmin(string path, string? arguments = null)
    {
        return Start(path, arguments, true);
    }

    /// <summary>
    ///     结束指定进程。
    /// </summary>
    /// <param name="process">要结束的进程实例</param>
    /// <param name="timeout">等待进程退出超时，以毫秒为单位，-1 表示无限制</param>
    /// <param name="force">指定是否强制结束：Windows 上通过带 <c>/F</c> 参数的 <c>TASKKILL.EXE</c>，其余平台直接强制结束</param>
    /// <returns>进程返回值，若等待超时将返回 <see cref="int.MinValue" /></returns>
    [AllowPlatformApi(typeof(OperatingSystem), nameof(OperatingSystem.IsWindows), "按操作系统选择进程终止方式。")]
    public static int Kill(Process process, int timeout = 3000, bool force = false)
    {
        if (!force) process.Kill();
        else if (OperatingSystem.IsWindows())
            Process.Start(
                new ProcessStartInfo("TASKKILL.EXE", $"/PID {process.Id} /F")
                {
                    UseShellExecute = false
                });
        else process.Kill();
        if (timeout == -1) process.WaitForExit();
        else if (timeout != 0) process.WaitForExit(timeout);
        return process.HasExited ? process.ExitCode : int.MinValue;
    }
}