namespace PCL.Download.Loaders;

/// <summary>提供 Cleanroom 安装器下载规格与更新日志地址。</summary>
public sealed class CleanroomInstallerSpecProvider
    : ILoaderInstallerSpecProvider<GameDownload.DlCleanroomListEntry>
{
    public LoaderInstallerSpec GetInstallerSpec(GameDownload.DlCleanroomListEntry entry)
    {
        return new LoaderInstallerSpec(
            $"cleanroom-{entry.ApiName}-installer.jar",
            null,
            [$"{entry.UrlBase}-installer.jar"]);
    }

    public string GetChangelogUrl(GameDownload.DlCleanroomListEntry entry)
    {
        return $"{entry.UrlBase}-changelog.txt";
    }
}
