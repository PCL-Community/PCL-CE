using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>LiteLoader 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class LiteLoaderModule(
    ILoaderVersionGrouper<GameDownload.DlLiteLoaderListEntry> grouper,
    ILoaderEntryFormatter<GameDownload.DlLiteLoaderListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlLiteLoaderListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind => DownloadLoaderKind.LiteLoader;

    public LoaderPageMetadata Metadata { get; } = new(
        "Download.Version.LiteLoader.Intro.Title",
        "Download.Version.LiteLoader.Intro.Description",
        "Download.Version.LiteLoader.LoadingList",
        "https://www.liteloader.com",
        false);

    public Loading.LoaderBase GetListLoader() => GameDownload.DlLiteLoaderListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new LiteLoaderPresenter(grouper, formatter, specProvider, saver, rowFactory);
}
