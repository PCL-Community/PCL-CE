namespace PCL;

/// <summary>实例本地资源页向业务层公开的页面契约，不是 UI 平台桥。</summary>
public interface ICompLocalPage
{
    bool LoadProgressVisible { get; set; }

    string? CurrentFolderPath { get; }

    void SetLoadText(string key);

    void RefreshUpdateInfo();

    void RefreshModList();

    bool IsMetadataTarget(LocalComp.CompLocalLoaderData data) => false;

    void RefreshMetadata() { }
}
