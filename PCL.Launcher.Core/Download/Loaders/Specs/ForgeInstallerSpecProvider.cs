namespace PCL.Download.Loaders;

/// <summary>提供 Forge 安装器下载规格与更新日志地址。</summary>
public sealed class ForgeInstallerSpecProvider
    : ILoaderInstallerSpecProvider<GameDownload.DlForgeVersionEntry>
{
    public LoaderInstallerSpec GetInstallerSpec(GameDownload.DlForgeVersionEntry entry)
    {
        var inherit = entry.Inherit.Replace("-", "_");
        var relativePath =
            $"{inherit}-{entry.FileVersion}/forge-{inherit}-{entry.FileVersion}-{entry.Category}.{entry.FileExtension}";
        return new LoaderInstallerSpec(
            $"forge-{entry.Inherit}-{entry.FileVersion}-{entry.Category}.{entry.FileExtension}",
            null,
            [
                $"https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge/{relativePath}",
                $"https://files.minecraftforge.net/maven/net/minecraftforge/forge/{relativePath}"
            ]);
    }

    public string GetChangelogUrl(GameDownload.DlForgeVersionEntry entry)
    {
        return
            $"https://files.minecraftforge.net/maven/net/minecraftforge/forge/{entry.Inherit}-{entry.VersionName}/forge-{entry.Inherit}-{entry.VersionName}-changelog.txt";
    }
}
