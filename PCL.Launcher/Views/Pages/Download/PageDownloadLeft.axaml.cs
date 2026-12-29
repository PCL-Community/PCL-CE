using Avalonia;
using Avalonia.Threading;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Navigation;
using PCL.Views.Shell;

namespace PCL.Views.Pages.Download;

/// <summary>下载页左栏：按页面描述生成「Minecraft 本体 / 社区资源 / 安装包」分组与子页。</summary>
public partial class PageDownloadLeft : MyPageLeft, IPageView, IRefreshable
{
    private static readonly PageDescriptor Page =
        PageCatalog.RequirePage(PageIds.Download);

    private readonly List<(SubPageId Sub, MyListItem Item)> _items = [];
    private SubPageId _current = SubPageIds.DownloadInstall;
    private bool _isSynchronizing;

    public PageDownloadLeft()
    {
        InitializeComponent();
        AnimatedControl = PanItem;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_items.Count != 0) return;
                BuildItems();
                Select(_current);
            },
            DispatcherPriority.Background);
        AttachedToVisualTree += (_, _) =>
        {
            HiddenFeatureState.Changed -= OnHiddenStateChanged;
            HiddenFeatureState.Changed += OnHiddenStateChanged;
            OnHiddenStateChanged();
        };
        DetachedFromVisualTree += (_, _) =>
            HiddenFeatureState.Changed -= OnHiddenStateChanged;
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
    }

    public override void OnNavigatedFrom()
    {
    }

    public void Refresh()
    {
        ClearCompCachesIfNeeded(_current);
        RefreshRequested?.Invoke(_current);
    }

    private static void ClearCompCachesIfNeeded(SubPageId subPage)
    {
        if (subPage != SubPageIds.DownloadMod
            && subPage != SubPageIds.DownloadPack
            && subPage != SubPageIds.DownloadDataPack
            && subPage != SubPageIds.DownloadResourcePack
            && subPage != SubPageIds.DownloadShader
            && subPage != SubPageIds.DownloadWorld)
            return;
        Comp.compProjectCache.Clear();
        Comp.compFilesCache.Clear();
    }

    public event Action<SubPageId>? PageSelected;

    public event Action<SubPageId>? RefreshRequested;

    /// <summary>再次点击已经选中的「Minecraft」项时触发，用于退出安装配置阶段。</summary>
    public event Action? InstallItemReselected;

    public void Select(SubPageId subPage)
    {
        _current = Page.NormalizeSubPage(subPage);
        _isSynchronizing = true;
        try
        {
            PageNavigationListBuilder.Select(_items, _current);
        }
        finally
        {
            _isSynchronizing = false;
        }
    }

    private void BuildItems()
    {
        var result = PageNavigationListBuilder.Build(
            Page,
            PanItem,
            HiddenFeatureState.ForceShow,
            sub =>
            {
                if (_isSynchronizing)
                    return;
                if (sub == SubPageIds.DownloadInstall && _current == sub)
                    InstallItemReselected?.Invoke();
                _current = sub;
                PageSelected?.Invoke(sub);
            },
            onRefresh: OnRefreshClicked,
            categoryMargin: new Thickness(13d, 10d, 5d, 4d));
        _items.Clear();
        _items.AddRange(result.Items);

        if (result.Items.FirstOrDefault(pair => pair.Sub == SubPageIds.DownloadInstall).Item
            is { } install)
            install.Click += (_, _) =>
            {
                if (_current == SubPageIds.DownloadInstall && install.Checked)
                    InstallItemReselected?.Invoke();
            };
    }

    private void OnHiddenStateChanged()
    {
        var visible = Page.VisibleSubPages(HiddenFeatureState.ForceShow);
        if (visible.Count != _items.Count
            || !visible
                .Select(sub => sub.Id)
                .ToHashSet()
                .SetEquals(_items.Select(pair => pair.Sub)))
            BuildItems();

        var normalized = Page.NormalizeSubPage(_current);
        if (normalized != _current && PageRouter.Current.Page == PageIds.Download)
            PageRouter.Navigate(PageIds.Download, normalized);
        else
            Select(normalized);
    }

    private void OnRefreshClicked(SubPageId subPage)
    {
        try
        {
            if (subPage != _current)
                PageRouter.Navigate(PageIds.Download, subPage);
            RefreshRequested?.Invoke(subPage);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "刷新下载子页失败");
        }
    }
}