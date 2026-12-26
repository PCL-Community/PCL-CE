namespace PCL.Views.Pages.Download;

/// <summary>单个加载器下载子页的声明式静态元数据。</summary>
internal sealed record LoaderPageMetadata(
    string TitleKey,
    string DescriptionKey,
    string LoadingKey,
    string WebsiteUrl,
    bool UsesFlatCard);
