namespace PCL.Download.Loaders;

/// <summary>为单个加载器条目提供安装器下载规格与更新日志地址的抽象。</summary>
public interface ILoaderInstallerSpecProvider<in TEntry>
{
    LoaderInstallerSpec? GetInstallerSpec(TEntry entry);

    string? GetChangelogUrl(TEntry entry);
}
