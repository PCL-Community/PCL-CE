using PCL.Core.Minecraft.Versioning;

namespace PCL.Download.Loaders;

/// <summary>
/// 识别 Minecraft 正式版并提取主版本系列键（如 <c>1.21.4</c> → <c>1.21</c>，<c>26.1.2</c> → <c>26.1</c>，<c>26.9</c> → <c>26.9</c>）。
/// 快照、预发布、愚人节或空版本返回 <see langword="false" />。
/// </summary>
public sealed class McReleaseVersionParser : IMcReleaseVersionParser
{
    public bool TryGetReleaseMainVersion(string? inherit, out string mainVersion)
    {
        return McVersionNormalizer.TryGetReleaseFamily(inherit, out mainVersion, allowPrerelease: false);
    }
}
