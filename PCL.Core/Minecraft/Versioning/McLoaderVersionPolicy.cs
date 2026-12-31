using System;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 集中维护各模组加载器与附属组件对应的 Minecraft 版本支持范围及兼容性规则。
/// </summary>
public static class McLoaderVersionPolicy
{
    /// <summary>Forge：标准版本号格式，MC 1.1 及以上。</summary>
    public static bool IsForgeApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        if (!McVersionNormalizer.IsStandardVersionFormat(minecraftVersion))
            return false;

        return Resolve(timeline).CompareGe(minecraftVersion, "1.1");
    }

    /// <summary>Cleanroom：仅支持 MC 1.12.2。</summary>
    public static bool IsCleanroomApplicable(string? minecraftVersion)
    {
        return string.Equals(minecraftVersion, "1.12.2", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>NeoForge：MC 1.20.1 及以上（含 1.20.1 过渡版及 1.20.2+ / 26.x+）。</summary>
    public static bool IsNeoForgeApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.CompareGe(minecraftVersion, "1.20.1");
    }

    /// <summary>Fabric：MC 18w43b 及以上（含正式版、快照与后续主版本）。</summary>
    public static bool IsFabricApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.CompareGe(minecraftVersion, "18w43b");
    }

    /// <summary>Legacy Fabric：MC 1.3 至 1.13.2。</summary>
    public static bool IsLegacyFabricApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.IsInRange(minecraftVersion, "1.3", "1.13.2");
    }

    /// <summary>OptiFine：官方下载目录与镜像支持的 MC 1.7.2 及以上。</summary>
    public static bool IsOptiFineApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.CompareGe(minecraftVersion, "1.7.2");
    }

    /// <summary>LiteLoader：标准版本号格式，官方支持范围 MC 1.5.2 至 1.12.2。</summary>
    public static bool IsLiteLoaderApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        if (!McVersionNormalizer.IsStandardVersionFormat(minecraftVersion))
            return false;

        return Resolve(timeline).IsInRange(minecraftVersion, "1.5.2", "1.12.2");
    }

    /// <summary>LabyMod 4：标准版本号格式，MC 1.8.9 及以上。</summary>
    public static bool IsLabyModApplicable(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        if (!McVersionNormalizer.IsStandardVersionFormat(minecraftVersion))
            return false;

        return Resolve(timeline).CompareGe(minecraftVersion, "1.8.9");
    }

    /// <summary>MC 1.14 至 1.15.2 的 Fabric + OptiFine 需要手动使用 OptiFabric Origins。</summary>
    public static bool RequiresOptiFabricOrigins(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.IsInRange(minecraftVersion, "1.14", "1.15.2");
    }

    /// <summary>MC 1.20.5 及以上 Fabric 与 OptiFine 不兼容。</summary>
    public static bool IsOptiFineIncompatibleWithFabric(
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.CompareGe(minecraftVersion, "1.20.5");
    }

    /// <summary>MC 1.13 至 1.14.3 的 OptiFine 与 Forge 不兼容。</summary>
    public static bool IsOptiFineIncompatibleWithForge(
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.IsInRange(minecraftVersion, "1.13", "1.14.3");
    }

    /// <summary>MC 1.16 及以上与 Forge / Fabric 同装 OptiFine 时提示兼容性风险。</summary>
    public static bool ShouldWarnModOptiFine(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.CompareGe(minecraftVersion, "1.16");
    }

    /// <summary>MC 18w43a（1.14 快照）及以上使用现代 OptiFine 安装器流程。</summary>
    public static bool UsesModernOptiFineInstaller(
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.CompareGe(minecraftVersion, "18w43a");
    }

    /// <summary>判断是否为 MC 1.8 之前的旧版 LiteLoader（1.7.10 及更早）。</summary>
    public static bool IsLegacyLiteLoader(string? minecraftVersion, McVersionTimeline? timeline = null)
    {
        var effective = Resolve(timeline);
        return effective.IsRecognized(minecraftVersion)
            && effective.Compare(minecraftVersion, "1.8") < 0;
    }

    private static McVersionTimeline Resolve(McVersionTimeline? timeline)
    {
        return timeline ?? McVersionTimelineStore.Default.Current;
    }
}
