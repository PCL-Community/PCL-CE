namespace PCL.Download.Loaders;

/// <summary>提供 OptiFine 安装器动态下载规格与更新日志链接。</summary>
public sealed class OptiFineInstallerSpecProvider(IOptiFineDownloadUrlResolver urlResolver)
    : ILoaderInstallerSpecProvider<GameDownload.DlOptiFineListEntry>
{
    public LoaderInstallerSpec GetInstallerSpec(GameDownload.DlOptiFineListEntry entry)
    {
        return new LoaderInstallerSpec(
            entry.NameFile ?? $"OptiFine-{entry.DisplayName ?? string.Empty}.jar",
            null,
            ResolveStageKey: "Minecraft.Download.Stage.ObtainOptiFineUrl",
            ResolveUrls: reportProgress => urlResolver.Resolve(entry, reportProgress));
    }

    public string GetChangelogUrl(GameDownload.DlOptiFineListEntry entry)
    {
        return $"https://optifine.net/changelog?f={entry.NameFile}";
    }
}
