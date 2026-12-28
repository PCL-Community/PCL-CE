using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PCL.Core.App.Localization;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>加载器列表公共 UI 构建器：统一列表行、悬停按钮、分组卡片与离屏虚拟化。</summary>
internal sealed class LoaderRowFactory : ILoaderRowFactory
{
    private const double RowHeight = 42d;

    public Control WrapVirtualRow(Func<MyListItem> factory)
    {
        return new MyVirtualizingElement<MyListItem>(factory)
        {
            Height = RowHeight,
            RecycleOffscreen = true
        };
    }

    public MyListItem CreateRow(
        string title,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null)
    {
        var item = new MyListItem
        {
            Title = title,
            Height = RowHeight,
            Type = MyListItem.CheckType.Clickable,
            Logo = $"{LauncherPaths.ImageRoot}{logoRelativePath}"
        };
        LocalizedText.Bind(item, MyListItem.InfoProperty, infoFactory);
        if (buttons is not null)
            item.Buttons = [.. buttons];
        item.Click += (_, _) => onClick();
        return item;
    }

    public MyListItem CreateRow(
        Func<string> titleFactory,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null)
    {
        var item = new MyListItem
        {
            Height = RowHeight,
            Type = MyListItem.CheckType.Clickable,
            Logo = $"{LauncherPaths.ImageRoot}{logoRelativePath}"
        };
        LocalizedText.Bind(item, MyListItem.TitleProperty, titleFactory);
        LocalizedText.Bind(item, MyListItem.InfoProperty, infoFactory);
        if (buttons is not null)
            item.Buttons = [.. buttons];
        item.Click += (_, _) => onClick();
        return item;
    }

    public MyIconButton CreateIconButton(
        string svgIcon,
        string toolTipKey,
        Action onClick,
        double logoScale = 1d)
    {
        var button = new MyIconButton
        {
            SvgIcon = svgIcon,
            LogoScale = logoScale,
            Theme = MyIconButton.Themes.Color
        };
        button.SetLocalizedValue(ToolTip.TipProperty, toolTipKey);
        button.Click += (_, _) => onClick();
        return button;
    }

    public MyIconButton CreateChangelogButton(Func<string?> urlFactory)
    {
        return CreateIconButton(
            "lucide/info",
            "Download.Version.Changelog",
            () =>
            {
                var url = urlFactory();
                if (!string.IsNullOrEmpty(url))
                    LauncherUi.Interaction?.OpenWebsite(url);
            },
            1.05d);
    }

    public TextBlock CreateAllVersionsLabel(int count)
    {
        var label = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(6d, 13d, 0d, 4d)
        };
        LocalizedText.Bind(
            label,
            TextBlock.TextProperty,
            () => Lang.Text("Download.Version.AllVersions", count));
        return label;
    }

    public MyCard CreateLazyGroupCard<TData>(
        Func<string> titleFactory,
        TData tagData,
        Action<StackPanel, TData> populate)
    {
        var card = new MyCard
        {
            Margin = new Thickness(0d, 0d, 0d, 15d)
        };
        LocalizedText.Bind(card, MyCard.TitleProperty, titleFactory);
        var stack = new StackPanel
        {
            Margin = new Thickness(20d, MyCard.SwapedHeight, 18d, 0d),
            Tag = tagData
        };
        card.Children.Add(stack);
        card.SwapControl = stack;
        card.InstallMethod = target =>
        {
            if (target.Tag is TData data)
                populate(target, data);
        };
        card.IsSwapped = true;
        return card;
    }
}
