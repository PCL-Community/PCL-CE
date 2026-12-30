using Avalonia.Controls;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器卡片内的虚拟化行、列表项与右侧悬停按钮 UI 工厂接口。</summary>
internal interface IInstallLoaderItemFactory
{
    Control CreateVersionList<T>(
        IReadOnlyList<T> versions,
        Func<T, string> title,
        Func<T, string> info,
        string logoRelativePath,
        Action<T> select,
        Action showChangelog) where T : class;

    Control WrapVirtualRow(Func<MyListItem> factory);

    MyListItem CreateItem(
        object entry,
        string title,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null);

    MyListItem CreateItem(
        object entry,
        Func<string> titleFactory,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null);

    MyIconButton CreateIconButton(
        string svgIcon,
        string toolTipKey,
        Action onClick,
        double logoScale = 1d);

    MyIconButton CreateChangelogButton(Action onClick);

    TextBlock CreateAllVersionsLabel(int count);

    string? GetLoaderStatusError(Loading.LoaderBase? loader);
}