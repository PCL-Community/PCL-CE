using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using PCL.Core.App.Localization;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>构建安装选择器卡片内的列表行、悬停按钮、虚拟化占位符与加载态错误文本。</summary>
internal sealed class InstallLoaderItemFactory : IInstallLoaderItemFactory
{
    private const double RowHeight = 42d;

    public Control CreateVersionList<T>(
        IReadOnlyList<T> versions,
        Func<T, string> title,
        Func<T, string> info,
        string logoRelativePath,
        Action<T> select,
        Action showChangelog) where T : class
    {
        return new VersionList<T>(
            title,
            info,
            logoRelativePath,
            select,
            () => CreateChangelogButton(showChangelog))
        {
            ClipToBounds = false,
            ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
            MinHeight = versions.Count * RowHeight,
            ItemsSource = versions
        };
    }

    public Control WrapVirtualRow(Func<MyListItem> factory)
    {
        return new MyVirtualizingElement<MyListItem>(factory)
        {
            Height = RowHeight,
            RecycleOffscreen = true
        };
    }

    public MyListItem CreateItem(
        object entry,
        string title,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null)
    {
        var item = CreateRow(entry, infoFactory, logoRelativePath, onClick, buttons);
        item.Title = title;
        return item;
    }

    public MyListItem CreateItem(
        object entry,
        Func<string> titleFactory,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons = null)
    {
        var item = CreateRow(entry, infoFactory, logoRelativePath, onClick, buttons);
        LocalizedText.Bind(item, MyListItem.TitleProperty, titleFactory);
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
            LogoScale = logoScale
        };
        button.SetLocalizedValue(ToolTip.TipProperty, toolTipKey);
        button.Click += (_, _) => onClick();
        return button;
    }

    public MyIconButton CreateChangelogButton(Action onClick)
    {
        return CreateIconButton("lucide/info", "Download.Version.Changelog", onClick, 1.05d);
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

    public string? GetLoaderStatusError(Loading.LoaderBase? loader)
    {
        if (loader is null)
            return Lang.Text("Download.Install.State.Getting");
        return loader.State switch
        {
            LoadState.Failed => Lang.Text(
                "Download.Install.State.GetVersionListFailed",
                loader.Error?.Message ?? Lang.Text("Download.Install.Error.OperationFailed")),
            LoadState.Waiting or LoadState.Loading => Lang.Text("Download.Install.State.Getting"),
            _ => null
        };
    }

    private static MyListItem CreateRow(
        object entry,
        Func<string> infoFactory,
        string logoRelativePath,
        Action onClick,
        IReadOnlyList<MyIconButton>? buttons)
    {
        var item = CreateRow(logoRelativePath);
        item.Tag = entry;
        LocalizedText.Bind(item, MyListItem.InfoProperty, infoFactory);
        if (buttons is not null)
            item.Buttons = [.. buttons];
        item.Click += (_, _) => onClick();
        return item;
    }

    private static MyListItem CreateRow(string logoRelativePath)
    {
        return new MyListItem
        {
            Height = RowHeight,
            Type = MyListItem.CheckType.Clickable,
            Logo = $"{LauncherPaths.ImageRoot}{logoRelativePath}"
        };
    }

    private sealed class VersionList<T>(
        Func<T, string> title,
        Func<T, string> info,
        string logoRelativePath,
        Action<T> select,
        Func<MyIconButton> createChangelogButton) : ItemsControl where T : class
    {
        protected override Type StyleKeyOverride => typeof(ItemsControl);

        protected override Control CreateContainerForItemOverride(
            object? item,
            int index,
            object? recycleKey)
        {
            var row = CreateRow(logoRelativePath);
            row.Buttons = [createChangelogButton()];
            row.Click += (_, _) =>
            {
                if (row.Tag is T entry) select(entry);
            };
            return row;
        }

        protected override void PrepareContainerForItemOverride(
            Control container,
            object? item,
            int index)
        {
            if (container is not MyListItem row || item is not T entry) return;
            row.Tag = entry;
            row.Title = title(entry);
            LocalizedText.Bind(row, MyListItem.InfoProperty, () => info(entry));
        }
    }
}