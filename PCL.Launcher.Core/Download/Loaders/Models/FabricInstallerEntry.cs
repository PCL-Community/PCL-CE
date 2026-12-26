namespace PCL.Download.Loaders;

/// <summary>Fabric / Legacy Fabric 安装器列表项值对象。</summary>
public sealed record FabricInstallerEntry(
    string Version,
    string Url,
    bool IsStable,
    bool IsLegacy);
