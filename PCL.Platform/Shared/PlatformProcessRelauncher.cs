using System.Diagnostics;
using PCL.Core.Platform;

namespace PCL.Platform;

public sealed class PlatformProcessRelauncher(PlatformKind kind) : IProcessRelauncher
{
    public Process? Relaunch(string? arguments = null)
    {
        if (kind == PlatformKind.MacOs
            && string.IsNullOrWhiteSpace(arguments)
            && TryStartMacBundle() is { } bundleProcess)
            return bundleProcess;

        var path = ResolvePath();
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory
        };
        if (!string.IsNullOrWhiteSpace(arguments))
            info.Arguments = arguments;

        return Process.Start(info);
    }

    private static Process? TryStartMacBundle()
    {
        var bundle = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", ".."));
        if (!Directory.Exists(bundle)
            || !bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            return null;

        var info = new ProcessStartInfo("open")
        {
            UseShellExecute = false
        };
        info.ArgumentList.Add("-n");
        info.ArgumentList.Add(bundle);
        return Process.Start(info);
    }

    private string ResolvePath()
    {
        if (kind == PlatformKind.Linux)
        {
            var selfPath = Environment.GetEnvironmentVariable("PCL_SELF_PATH");
            if (!string.IsNullOrWhiteSpace(selfPath) && File.Exists(selfPath))
                return selfPath;
        }

        return Environment.ProcessPath
            ?? Path.Combine(AppContext.BaseDirectory, "PCL.Launcher");
    }
}