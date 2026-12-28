using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>LabyMod 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class LabyModLoaderModule(
    ILoaderEntryFormatter<LabyModChannelEntry> formatter,
    ILoaderInstallerSpecProvider<LabyModChannelEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind => DownloadLoaderKind.LabyMod;

    public LoaderPageMetadata Metadata { get; } = new(
        "Download.Version.LabyMod.Intro.Title",
        "Download.Version.LabyMod.Intro.Description",
        "Download.Version.LabyMod.LoadingList",
        "https://labymod.net",
        true);

    public Loading.LoaderBase GetListLoader() => GameDownload.DlLabyModListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new LabyModLoaderPresenter(formatter, specProvider, saver, rowFactory);
}
