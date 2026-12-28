using PCL.Download.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>执行加载器安装器“另存为”下载流程的抽象。</summary>
public interface ILoaderInstallerSaver
{
    void Save(LoaderInstallerSpec? spec);
}
