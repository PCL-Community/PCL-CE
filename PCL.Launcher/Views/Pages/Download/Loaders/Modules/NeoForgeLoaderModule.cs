using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>NeoForge 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class NeoForgeLoaderModule(
    ILoaderVersionGrouper<GameDownload.DlNeoForgeListEntry> grouper,
    ILoaderFeaturedSelector<GameDownload.DlNeoForgeListEntry> featuredSelector,
    ILoaderEntryFormatter<GameDownload.DlNeoForgeListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlNeoForgeListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind => DownloadLoaderKind.NeoForge;

    public LoaderPageMetadata Metadata { get; } = new(
        "Download.Version.NeoForge.Intro.Title",
        "Download.Version.NeoForge.Intro.Description",
        "Download.Version.NeoForge.LoadingList",
        "https://neoforged.net/",
        false);

    public Loading.LoaderBase GetListLoader() => GameDownload.DlNeoForgeListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new NeoForgeLoaderPresenter(
            grouper,
            featuredSelector,
            formatter,
            specProvider,
            saver,
            rowFactory);
}
