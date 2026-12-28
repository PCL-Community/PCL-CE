namespace PCL.Views.Pages.Download;

/// <summary>按 <see cref="DownloadLoaderKind" /> 解析对应加载器模块的注册表接口。</summary>
internal interface ILoaderPageRegistry
{
    ILoaderPageModule Get(DownloadLoaderKind kind);
}
