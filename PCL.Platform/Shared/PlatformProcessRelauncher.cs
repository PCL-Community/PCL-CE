using System.Diagnostics;
using PCL.Core.Logging;
using PCL.Core.Platform;

namespace PCL.Platform;

/// <summary>Windows / Linux / macOS 跨平台重拉起实现。</summary>
public sealed class PlatformProcessRelauncher(PlatformKind kind) : IProcessRelauncher
{
    public Process? RelaunchCurrent(IEnumerable<string>? arguments = null)
    {
        if (kind == PlatformKind.MacOs)
        {
            var bundle = ResolveCurrentMacAppBundle();
            if (bundle is not null)
                return LaunchMacBundle(bundle, arguments);
        }

        return LaunchExecutable(ResolveCurrentExecutablePath(), arguments);
    }

    public Process? LaunchTarget(string targetPath, IEnumerable<string>? arguments = null)
    {
        return string.IsNullOrWhiteSpace(targetPath)
            ? null
            : kind == PlatformKind.MacOs
            && Directory.Exists(targetPath)
            && targetPath.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                ? LaunchMacBundle(targetPath, arguments)
                : LaunchExecutable(targetPath, arguments);
    }

    private static Process? LaunchExecutable(string executablePath, IEnumerable<string>? arguments)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return null;

        var info = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory
        };
        if (arguments is not null)
            foreach (var arg in arguments)
                info.ArgumentList.Add(arg);

        return Process.Start(info);
    }

    private static Process? LaunchMacBundle(string bundlePath, IEnumerable<string>? arguments)
    {
        try
        {
            var info = new ProcessStartInfo("open")
            {
                UseShellExecute = false
            };
            info.ArgumentList.Add("-n");
            info.ArgumentList.Add(bundlePath);
            if (arguments is not null)
            {
                var argList = new List<string>(arguments);
                if (argList.Count > 0)
                {
                    info.ArgumentList.Add("--args");
                    foreach (var arg in argList)
                        info.ArgumentList.Add(arg);
                }
            }

            return Process.Start(info);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Platform", $"使用 open -n 启动 macOS 应用包失败：{bundlePath}");
            return null;
        }
    }

    private static string? ResolveCurrentMacAppBundle()
    {
        try
        {
            var bundle = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
            return Directory.Exists(bundle)
                && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                    ? bundle
                    : null;
        }
        catch
        {
            return null;
        }
    }

    private string ResolveCurrentExecutablePath()
    {
        if (kind == PlatformKind.Linux)
        {
            var selfPath = Environment.GetEnvironmentVariable("PCL_SELF_PATH");
            if (!string.IsNullOrWhiteSpace(selfPath) && File.Exists(selfPath))
                return selfPath;
        }

        return Environment.ProcessPath
            ?? Path.Combine(
                AppContext.BaseDirectory,
                kind == PlatformKind.Windows ? "PCL.Launcher.exe" : "PCL.Launcher");
    }
}

/// <summary>默认空实现：待 better-apiv3 补齐 Sparkle Appcast 后替换为 Sparkle.framework 桥接。</summary>
public sealed class NoOpMacOsExternalUpdater : IMacOsExternalUpdater
{
    public bool IsAvailable => false;

    public Task<bool> CheckForUpdatesAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(false);
    }
}