using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Navigation;
using PCL.Views.Shell;

namespace PCL.Views.Pages.Setup;

public partial class PageSetupLeft : MyPageLeft
{
    private static readonly PageDescriptor Page = PageCatalog.RequirePage(PageIds.Setup);
    private readonly List<(TextBlock Title, string GroupKey)> _groups = [];
    private readonly List<(SubPageId Sub, MyListItem Item)> _items = [];
    private readonly PageSetupLeftViewModel _viewModel;
    private bool _isSynchronizing;
    private Func<SubPageId, Control?>? _pageProvider;

    public PageSetupLeft()
        : this(new PageSetupLeftViewModel())
    {
    }

    public PageSetupLeft(PageSetupLeftViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        AnimatedControl = PanItem;

        HiddenSettingChanged += OnHiddenStateChanged;
        HiddenFeatureState.Changed += OnHiddenStateChanged;
        AttachedToVisualTree += (_, _) => EnsureItems();
        Loaded += (_, _) => ApplyHiddenState();
    }

    public event Action<SubPageId>? PageSelected;

    public static event Action? HiddenSettingChanged;

    public void AttachPageProvider(Func<SubPageId, Control?> provider)
    {
        _pageProvider = provider;
        Dispatcher.UIThread.Post(EnsureItems, DispatcherPriority.Background);
    }

    private void EnsureItems()
    {
        if (_items.Count != 0) return;
        BuildItems();
        Select(_viewModel.PageId);
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        ApplyHiddenState();
    }

    public override void OnNavigatedFrom()
    {
    }

    public void Select(SubPageId subPage)
    {
        _viewModel.PageId = subPage;
        _isSynchronizing = true;
        try
        {
            PageNavigationListBuilder.Select(_items, subPage);
        }
        finally
        {
            _isSynchronizing = false;
        }

        ApplyHiddenState();
    }

    public void ApplyHiddenState()
    {
        try
        {
            foreach (var (sub, item) in _items)
                item.IsVisible = !IsSubPageHidden(sub);
            foreach (var (title, groupKey) in _groups)
                title.IsVisible = _items.Any(pair =>
                    string.Equals(Page.FindSubPage(pair.Sub)?.GroupKey, groupKey, StringComparison.Ordinal)
                    && pair.Item.IsVisible);
            PanItem.IsVisible = HiddenFeatureState.ForceShow
                || Page.VisibleSubPageCount() >= 2;
        }
        catch (Exception)
        {
            // ignored
        }
    }

    public static SubPageId FirstVisible()
    {
        return Page.FirstVisibleSubPage();
    }

    public static bool IsSubPageHidden(SubPageId subPage)
    {
        if (HiddenFeatureState.ForceShow)
            return false;
        var descriptor = Page.FindSubPage(subPage);
        return descriptor is not null && !PageDescriptor.IsVisible(descriptor);
    }

    public static void NotifyHiddenSettingChanged()
    {
        HiddenSettingChanged?.Invoke();
    }

    private void BuildItems()
    {
        var result = PageNavigationListBuilder.Build(
            Page,
            PanItem,
            HiddenFeatureState.ForceShow,
            subPage =>
            {
                if (!_isSynchronizing)
                    PageSelected?.Invoke(subPage);
            },
            _pageProvider,
            RefreshPage,
            resetSub => _ = ResetPageAsync(resetSub),
            includeHidden: true);
        _items.Clear();
        _items.AddRange(result.Items);
        _groups.Clear();
        _groups.AddRange(result.Groups);
    }

    private void OnHiddenStateChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnHiddenStateChanged);
            return;
        }

        ApplyHiddenState();

        var normalized = Page.NormalizeSubPage(_viewModel.PageId, HiddenFeatureState.ForceShow);
        if (normalized != _viewModel.PageId && PageRouter.Current.Page == PageIds.Setup)
        {
            PageRouter.Navigate(PageIds.Setup, normalized);
            return;
        }

        Select(normalized);
    }

    private void RefreshPage(SubPageId subPage)
    {
        try
        {
            var page = _pageProvider?.Invoke(subPage);
            if (page is IRefreshable refreshable)
                refreshable.Refresh();
            PageSelected?.Invoke(subPage);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "刷新设置子页面失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }
    }

    private async Task ResetPageAsync(SubPageId subPage)
    {
        if (!await _viewModel.ConfirmResetAsync(subPage)) return;

        var page = _pageProvider?.Invoke(subPage);
        if (page is ISetupResetPage resettable)
            resettable.Reset();
        PageSelected?.Invoke(subPage);
    }
}
