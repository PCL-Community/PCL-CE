using PCL.Core.IO;

namespace PCL.Download.Loaders;

/// <summary>提供 Fabric / Legacy Fabric 安装器下载规格与更新日志链接。</summary>
public sealed class FabricInstallerSpecProvider : ILoaderInstallerSpecProvider<FabricInstallerEntry>
{
    public const string ChangelogUrl = "https://fabricmc.net/blog";

    public LoaderInstallerSpec GetInstallerSpec(FabricInstallerEntry entry)
    {
        var title = entry.IsLegacy ? entry.Version : entry.Version.Replace("+build", "");
        return new LoaderInstallerSpec(
            Files.GetFileNameFromPath(string.IsNullOrEmpty(entry.Url) ? title : entry.Url),
            entry.IsLegacy
                ? "Download.Version.Installer.LegacyFabric.Filter"
                : "Download.Version.Installer.Fabric.Filter",
            [entry.Url]);
    }

    public string? GetChangelogUrl(FabricInstallerEntry entry)
    {
        return entry.IsLegacy ? null : ChangelogUrl;
    }
}
