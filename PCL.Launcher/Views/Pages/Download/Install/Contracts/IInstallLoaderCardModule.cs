using Avalonia.Controls;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装配置页单个加载器/附属组件卡片的模块契约（开闭原则：新增卡片无需修改选择器）。</summary>
internal interface IInstallLoaderCardModule
{
    InstallLoaderCardMetadata Metadata { get; }

    Loading.LoaderBase? GetListLoader(InstallLoaderCardContext context);

    bool IsApplicable(string minecraftName, InstallLoaderSelection selection);

    string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName);

    string? GetError(InstallLoaderCardContext context);

    object ComputeBodySignature(InstallLoaderCardContext context);

    bool PopulateBody(StackPanel body, InstallLoaderCardContext context);

    void Select(object entry, InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags);

    void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags);
}
