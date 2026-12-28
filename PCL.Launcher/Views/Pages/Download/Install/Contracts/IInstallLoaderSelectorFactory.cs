using Avalonia.Controls;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>创建注入全部加载器卡片模块与领域服务的 <see cref="InstallLoaderSelector" /> 实例。</summary>
public interface IInstallLoaderSelectorFactory
{
    internal InstallLoaderSelector Create(
        StackPanel host,
        Action onChanged,
        InstallLoaderSelection? selection = null);
}
