using System;
using System.Collections.Generic;
using System.Linq;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

/// <summary>按平台能力解析本次启动使用的渲染器。</summary>
public static class GameRendererSelection
{
    public static IPlatformCapabilities Capabilities =>
        ApplicationRuntime.GetService<IPlatformCapabilities>()
        ?? PlatformCapabilities.Windows;

    public static GameRenderer Resolve(ILaunchSettings settings)
    {
        var value = settings.InstanceRenderer == 0
            ? settings.Renderer
            : settings.InstanceRenderer - 1;
        return Normalize(value, Capabilities.SupportedRenderers);
    }

    public static GameRenderer Resolve(
        int globalValue,
        int instanceValue,
        IReadOnlyList<GameRenderer> supportedRenderers)
    {
        var value = instanceValue == 0 ? globalValue : instanceValue - 1;
        return Normalize(value, supportedRenderers);
    }

    public static GameRenderer Normalize(
        int value,
        IReadOnlyList<GameRenderer> supportedRenderers)
    {
        var renderer = (GameRenderer)value;
        return Enum.IsDefined(renderer) && supportedRenderers.Contains(renderer)
            ? renderer
            : GameRenderer.Default;
    }
}
