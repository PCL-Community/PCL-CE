using PCL.Core.Utils;

namespace PCL.Download.Loaders;

/// <summary>
/// 识别 Minecraft 正式版并提取主版本/Drop 键（如 <c>1.21.4</c> → <c>1.21</c>，<c>26.1.2</c> → <c>26.1</c>）。
/// 快照、预发布、愚人节或空版本返回 <see langword="false" />。
/// </summary>
public sealed class McReleaseVersionParser : IMcReleaseVersionParser
{
    public bool TryGetReleaseMainVersion(string? inherit, out string mainVersion)
    {
        mainVersion = string.Empty;
        if (string.IsNullOrWhiteSpace(inherit))
            return false;

        var trimmed = inherit.Trim();
        if (!MinecraftInstanceInfo.IsFormatFit(trimmed) || !RegexPatterns.McNormalVersion.IsMatch(trimmed))
            return false;

        var segments = trimmed.Split('.');
        mainVersion = $"{segments[0]}.{segments[1]}";
        return true;
    }
}
