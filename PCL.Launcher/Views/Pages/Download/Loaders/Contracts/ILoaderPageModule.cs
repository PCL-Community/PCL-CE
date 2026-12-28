namespace PCL.Views.Pages.Download;

/// <summary>单个加载器下载子页的完整模块契约：新增加载器只需新增实现并注册，无需修改页面与注册表。</summary>
internal interface ILoaderPageModule
{
    DownloadLoaderKind Kind { get; }

    LoaderPageMetadata Metadata { get; }

    Loading.LoaderBase GetListLoader();

    ILoaderListPresenter CreatePresenter();
}
