namespace PCL.Download.Loaders;

/// <summary>提供 LabyMod 安装器下载规格与下载页链接。</summary>
public sealed class LabyModInstallerSpecProvider
    : ILoaderInstallerSpecProvider<LabyModChannelEntry>
{
    public const string ChangelogUrl = "https://www.labymod.net/zh_Hans/download";

    public LoaderInstallerSpec GetInstallerSpec(LabyModChannelEntry entry)
    {
        return new LoaderInstallerSpec(
            entry.IsSnapshot ? "LabyMod4SnapshotInstaller.jar" : "LabyMod4ProductionInstaller.jar",
            "Download.Version.Installer.LabyMod.Filter",
            [
                entry.IsSnapshot
                    ? "https://releases.labymod.net/api/v1/installer/snapshot/java"
                    : "https://releases.labymod.net/api/v1/installer/production/java"
            ]);
    }

    public string GetChangelogUrl(LabyModChannelEntry entry)
    {
        return ChangelogUrl;
    }
}
