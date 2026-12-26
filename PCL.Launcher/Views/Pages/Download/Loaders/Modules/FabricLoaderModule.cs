using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>Fabric / Legacy Fabric 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class FabricLoaderModule(
    bool isLegacy,
    ILoaderEntryFormatter<FabricInstallerEntry> formatter,
    ILoaderInstallerSpecProvider<FabricInstallerEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind =>
        isLegacy ? DownloadLoaderKind.LegacyFabric : DownloadLoaderKind.Fabric;

    public LoaderPageMetadata Metadata { get; } = isLegacy
        ? new(
            "Download.Version.LegacyFabric.Intro.Title",
            "Download.Version.LegacyFabric.Intro.Description",
            "Download.Version.LegacyFabric.LoadingList",
            "https://legacyfabric.net/",
            true)
        : new(
            "Download.Version.Fabric.Intro.Title",
            "Download.Version.Fabric.Intro.Description",
            "Download.Version.Fabric.LoadingList",
            "https://www.fabricmc.net",
            true);

    public Loading.LoaderBase GetListLoader() => isLegacy
        ? GameDownload.DlLegacyFabricListLoader
        : GameDownload.DlFabricListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new FabricLoaderPresenter(isLegacy, formatter, specProvider, saver, rowFactory);
}
