using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>Cleanroom 下载子页模块：仅负责元数据声明与 Presenter 创建。</summary>
internal sealed class CleanroomLoaderModule(
    ILoaderVersionGrouper<GameDownload.DlCleanroomListEntry> grouper,
    ILoaderEntryFormatter<GameDownload.DlCleanroomListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlCleanroomListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderPageModule
{
    public DownloadLoaderKind Kind => DownloadLoaderKind.Cleanroom;

    public LoaderPageMetadata Metadata { get; } = new(
        "Download.Version.Cleanroom.Intro.Title",
        "Download.Version.Cleanroom.Intro.Description",
        "Download.Version.Cleanroom.LoadingList",
        "https://cleanroommc.com/zh/",
        false);

    public Loading.LoaderBase GetListLoader() => GameDownload.DlCleanroomListLoader;

    public ILoaderListPresenter CreatePresenter() =>
        new CleanroomLoaderPresenter(grouper, formatter, specProvider, saver, rowFactory);
}
