namespace PCL.Install.Selection;

/// <summary>归一化 Minecraft 版本字符串用于 Fabric / 附属组件匹配。</summary>
public interface IGameVersionNormalizer
{
    string Normalize(string version);
}
