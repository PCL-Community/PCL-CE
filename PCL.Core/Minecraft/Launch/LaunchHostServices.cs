using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

/// <summary>启动相关路径。</summary>
public static class LaunchPaths
{
    public static string PureAsciiDirectory
    {
        get
        {
            var data = Paths.Data;
            if (data.All(character => character < 128))
                return MinecraftInstancePaths.EnsureTrailingSeparator(data);

            var temp = Path.GetTempPath();
            return temp.All(character => character < 128)
                ? MinecraftInstancePaths.EnsureTrailingSeparator(temp)
                : ApplicationRuntime.GetService<IPlatformPathService>()?.GetPureAsciiDirectory()
                ?? MinecraftInstancePaths.EnsureTrailingSeparator(Path.Combine(temp, "PCL"));
        }
    }

    public static string MesaLoader =>
        Path.Combine(
            PureAsciiDirectory,
            "mesa-loader-windows",
            JvmArgumentBuilder.MesaLoaderWindowsVersion,
            "Loader.jar");

    public static string LogDirectory => Path.Combine(Paths.Data, "Log");

    public static string ScriptExtension =>
        ApplicationRuntime.GetService<ILaunchScriptService>()?.FileExtension ?? ".sh";

    public static string LatestScriptPath =>
        Path.Combine(Paths.Data, $"LatestLaunch{ScriptExtension}");
}

/// <summary>导出启动脚本。</summary>
public sealed class LaunchScriptExporter(ILaunchScriptService? service = null)
{
    private readonly ILaunchScriptService? _service = service
        ?? ApplicationRuntime.GetService<ILaunchScriptService>();

    public string Export(
        MinecraftInstance instance,
        JavaEntry java,
        IReadOnlyList<string> arguments,
        string? customGlobalCommand,
        string? customVersionCommand,
        string? targetPath,
        LaunchCredential? credential = null)
    {
        if (_service is null)
            throw new InvalidOperationException("启动脚本服务尚未初始化");

        var path = targetPath ?? LaunchPaths.LatestScriptPath;
        var safeArguments = new List<string>();
        var tokenValue = false;
        foreach (var argument in arguments)
        {
            var filtered = LaunchLogFilter.FilterAccessToken(
                argument,
                '*',
                credential?.AccessToken,
                credential?.Uuid);
            if (tokenValue && filtered.Length > 10 && argument != credential?.Uuid)
                filtered = filtered[..5] + new string('*', filtered.Length - 10) + filtered[^5..];
            safeArguments.Add(_service.QuoteArgument(filtered));
            tokenValue = argument == "--accessToken";
        }

        var safeGlobalCommand = LaunchLogFilter.FilterAccessToken(
            customGlobalCommand ?? string.Empty,
            '*',
            credential?.AccessToken,
            credential?.Uuid);
        var safeVersionCommand = LaunchLogFilter.FilterAccessToken(
            customVersionCommand ?? string.Empty,
            '*',
            credential?.AccessToken,
            credential?.Uuid);

        var script = _service.CreateScript(
            new LaunchScriptOptions(
                ClassPathBuilder.Shorten(instance.WorkingDirectory),
                java.Installation.JavaExePath,
                string.Join(' ', safeArguments),
                safeGlobalCommand,
                safeVersionCommand,
                java.Installation.MajorVersion,
                $"启动 {instance.Name}",
                "正在启动 Minecraft",
                "游戏已退出"));
        var encoding = java.Installation.MajorVersion > 8
            ? new UTF8Encoding(false)
            : Encoding.Default;
        Files.WriteAllText(path, script, encoding);
        _service.MakeExecutable(path);
        return path;
    }
}

/// <summary>为启动流程提供资源。</summary>
public interface ILaunchResourceProvider
{
    Stream? OpenResource(string name);
}

/// <summary>默认资源提供器，优先使用应用资源存储，其次查找 Resources 前缀。</summary>
public sealed class DefaultLaunchResourceProvider : ILaunchResourceProvider
{
    public Stream? OpenResource(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return Basics.GetResourceStream(name)
            ?? Basics.GetResourceStream($"Resources/{name}")
            ?? Basics.GetResourceStream(name.TrimStart('/'));
    }
}

/// <summary>将启动所需的可选资源释放到纯 ASCII 目录。</summary>
public sealed class LaunchResourceProvisioner(ILaunchResourceProvider? provider = null)
{
    private static readonly Lock _Sync = new();

    private readonly ILaunchResourceProvider _provider =
        provider ?? new DefaultLaunchResourceProvider();

    public string Extract(string resourceName, string fileName, string? directory = null)
    {
        directory ??= LaunchPaths.PureAsciiDirectory;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        lock (_Sync)
        {
            try
            {
                using var source = _provider.OpenResource(resourceName)
                    ?? throw new FileNotFoundException($"启动资源未找到：{resourceName}");
                using var target = new FileStream(
                    path,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None);
                source.CopyTo(target);
            }
            catch (Exception ex)
            {
                if (!File.Exists(path))
                    throw new FileNotFoundException($"释放启动资源失败：{resourceName}", ex);
                LogWrapper.Warn(ex, "Launch", $"启动资源释放失败，继续使用已有文件：{path}");
            }
        }

        return path;
    }

    public string? TryExtract(string resourceName, string fileName, string? directory = null)
    {
        try
        {
            return Extract(resourceName, fileName, directory);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", $"无法释放可选启动资源：{resourceName}");
            return null;
        }
    }
}