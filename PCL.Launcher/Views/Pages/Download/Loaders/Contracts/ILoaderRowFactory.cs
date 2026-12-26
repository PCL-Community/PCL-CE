using Avalonia.Controls;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>加载器版本列表项与懒加载分组卡片的 UI 工厂接口。</summary>
internal interface ILoaderRowFactory
{
    Control WrapVirtualRow(Func<MyListItem> factory);

    MyListItem CreateRow(
        string title,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null);

    MyListItem CreateRow(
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

    MyIconButton CreateChangelogButton(Func<string?> urlFactory);

    TextBlock CreateAllVersionsLabel(int count);

    MyCard CreateLazyGroupCard<TData>(
        Func<string> titleFactory,
        TData tagData,
        Action<StackPanel, TData> populate);
}
