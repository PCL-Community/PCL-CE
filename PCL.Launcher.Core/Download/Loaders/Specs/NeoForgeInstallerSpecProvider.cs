namespace PCL.Download.Loaders;

/// <summary>提供 NeoForge 安装器下载规格与更新日志地址。</summary>
public sealed class NeoForgeInstallerSpecProvider
    : ILoaderInstallerSpecProvider<GameDownload.DlNeoForgeListEntry>
{
    public LoaderInstallerSpec GetInstallerSpec(GameDownload.DlNeoForgeListEntry entry)
    {
        return new LoaderInstallerSpec(
            $"neoforge-{entry.ApiName}-installer.jar",
            null,
            [
                $"{entry.UrlBase.Replace(
                    "maven.neoforged.net/releases",
                    "bmclapi2.bangbang93.com/maven")}-installer.jar",
                $"{entry.UrlBase}-installer.jar"
            ]);
    }

    public string GetChangelogUrl(GameDownload.DlNeoForgeListEntry entry)
    {
        return $"{entry.UrlBase}-changelog.txt";
    }
}
