using System.Diagnostics;
using PCL.Core.App;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Platform;
using PCL.Core.Utils.OS;
using PCL.Network;

namespace PCL;

/// <summary>解析渲染器配置，并按平台接入方式应用到游戏启动。</summary>
internal static class GameRendererLaunch
{
    private static GameRenderer? _launchRenderer;
    private static string? _launchInstancePath;

    /// <summary>解析当前实例实际使用的渲染器。</summary>
    public static GameRenderer Resolve(MinecraftInstance? instance)
    {
        return _launchRenderer is { } renderer
            && instance is not null
            && string.Equals(instance.Directory, _launchInstancePath, StringComparison.Ordinal)
                ? renderer
                : ResolveConfigured(instance);
    }

    /// <summary>固定本次启动使用的渲染器，避免文件下载与 JVM 参数构建阶段解析出不同结果。</summary>
    public static void BeginLaunch(MinecraftInstance? instance)
    {
        BeginLaunch(ResolveConfigured(instance), instance);
    }

    internal static void BeginLaunch(GameRenderer renderer, MinecraftInstance? instance)
    {
        _launchRenderer = renderer;
        _launchInstancePath = instance?.Directory;
    }

    /// <summary>结束本次启动的渲染器快照。</summary>
    public static void EndLaunch()
    {
        _launchRenderer = null;
        _launchInstancePath = null;
    }

    private static GameRenderer ResolveConfigured(MinecraftInstance? instance)
    {
        var instanceValue = instance is null
            ? 0
            : Config.Instance.Renderer[instance.Directory];
        return Resolve(Config.Launch.Renderer, instanceValue);
    }

    internal static GameRenderer Resolve(int globalValue, int instanceValue)
    {
        return Resolve(
            globalValue,
            instanceValue,
            ApplicationRuntime.Current.Platform.Capabilities.SupportedRenderers);
    }

    internal static GameRenderer Resolve(
        int globalValue,
        int instanceValue,
        IReadOnlyList<GameRenderer> supportedRenderers)
    {
        var value = instanceValue == 0 ? globalValue : instanceValue - 1;
        return Normalize(value, supportedRenderers);
    }

    internal static GameRenderer Normalize(
        int value,
        IReadOnlyList<GameRenderer> supportedRenderers)
    {
        var renderer = (GameRenderer)value;
        return Enum.IsDefined(renderer) && supportedRenderers.Contains(renderer)
            ? renderer
            : GameRenderer.Default;
    }

    /// <summary>按平台要求向 JVM 参数中加入渲染器支持。</summary>
    public static void AddJvmArguments(List<string> jvmArguments, MinecraftInstance? instance)
    {
        if (ApplicationRuntime.Current.Platform.Capabilities.RendererBackend
            != RendererBackend.MesaLoaderWindows)
            return;

        var renderer = Resolve(instance);
        if (renderer == GameRenderer.Default)
            return;

        var rendererName = renderer switch
        {
            GameRenderer.Llvmpipe => "llvmpipe",
            GameRenderer.D3D12 => "d3d12",
            GameRenderer.Zink => "zink",
            _ => throw new ArgumentOutOfRangeException(nameof(renderer), renderer, null)
        };
        var agentPath = LauncherPaths.MesaLoaderWindowsTargetFile;
        if (!File.Exists(agentPath))
        {
            LauncherCommon.Log(
                $"Mesa Loader 文件不存在，已跳过 {rendererName} 渲染器设置",
                LauncherLogLevel.Developer);
            return;
        }

        jvmArguments.Insert(0, $"-javaagent:\"{agentPath}\"={rendererName}");
    }

    /// <summary>按平台要求向游戏进程注入渲染器环境变量。</summary>
    public static void ApplyEnvironment(
        ProcessStartInfo startInfo,
        MinecraftInstance? instance,
        Action<string> log)
    {
        if (ApplicationRuntime.Current.Platform.Capabilities.RendererBackend
            != RendererBackend.MesaEnvironment)
            return;

        var environment = ApplicationRuntime.Current.Platform.LaunchEnvironment;
        if (!environment.IsSupported)
            return;

        environment.ApplyRenderer(startInfo, Resolve(instance), log);
    }

    /// <summary>获取当前平台与渲染器选择所需的支持文件下载项。</summary>
    public static DownloadFile? CreateDownload(MinecraftInstance? instance)
    {
        if (ApplicationRuntime.Current.Platform.Capabilities.RendererBackend
            != RendererBackend.MesaLoaderWindows)
            return null;

        var renderer = Resolve(instance);
        if (renderer == GameRenderer.Default
            || File.Exists(LauncherPaths.MesaLoaderWindowsTargetFile))
            return null;

        var arch = SystemInfo.Is32BitSystem ? "x86"
            : SystemInfo.IsArm64System ? "arm64"
            : "x64";
        var downloadAddress =
            "https://mirrors.cloud.tencent.com/nexus/repository/maven-public/"
            + $"org/glavo/mesa-loader-windows/{LauncherPaths.MesaLoaderWindowsVersion}/"
            + $"mesa-loader-windows-{LauncherPaths.MesaLoaderWindowsVersion}-{arch}.jar";
        return new DownloadFile([downloadAddress], LauncherPaths.MesaLoaderWindowsTargetFile);
    }
}