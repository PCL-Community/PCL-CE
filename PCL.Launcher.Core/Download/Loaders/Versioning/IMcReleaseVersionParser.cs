namespace PCL.Download.Loaders;

/// <summary>解析 Minecraft 正式版主版本/Drop 分组键的抽象。</summary>
public interface IMcReleaseVersionParser
{
    bool TryGetReleaseMainVersion(string? inherit, out string mainVersion);
}
