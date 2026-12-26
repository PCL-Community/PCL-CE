using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>OptiFine 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class OptiFineLoaderModule(
    ILoaderVersionGrouper<GameDownload.DlOptiFineListEntry> grouper,
    ILoaderEntryFormatter<GameDownload.DlOptiFineListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlOptiFineListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind => DownloadLoaderKind.OptiFine;

    public LoaderPageMetadata Metadata { get; } = new(
        "Download.Version.Optifine.Intro.Title",
        "Download.Version.Optifine.Intro.Description",
        "Download.Version.Optifine.LoadingList",
        "https://www.optifine.net/",
        false);

    public Loading.LoaderBase GetListLoader() => GameDownload.DlOptiFineListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new OptiFineLoaderPresenter(grouper, formatter, specProvider, saver, rowFactory);
}
