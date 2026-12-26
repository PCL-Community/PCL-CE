using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>Forge 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class ForgeLoaderModule(
    ILoaderFeaturedSelector<GameDownload.DlForgeVersionEntry> featuredSelector,
    ILoaderEntryFormatter<GameDownload.DlForgeVersionEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlForgeVersionEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind => DownloadLoaderKind.Forge;

    public LoaderPageMetadata Metadata { get; } = new(
        "Download.Version.Forge.Intro.Title",
        "Download.Version.Forge.Intro.Description",
        "Download.Version.Forge.LoadingList",
        "https://files.minecraftforge.net",
        false);

    public Loading.LoaderBase GetListLoader() => GameDownload.DlForgeListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new ForgeLoaderPresenter(featuredSelector, formatter, specProvider, saver, rowFactory);
}
