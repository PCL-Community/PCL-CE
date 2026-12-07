using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App.Localization;
using PCL.Core.UI.Hints;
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
        Loaded += (_, _) => ApplyHiddenState();
    }

    public event Action<SubPageId>? PageSelected;

    public static event Action? HiddenSettingChanged;

    public void AttachPageProvider(Func<SubPageId, Control?> provider)
    {
        _pageProvider = provider;
        BuildItems();
        ApplyHiddenState();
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
            var visible = Page
                .VisibleSubPages(HiddenFeatureState.ForceShow)
                .Select(descriptor => descriptor.Id)
                .ToHashSet();
            foreach (var (sub, item) in _items)
                item.IsVisible = visible.Contains(sub);

            var visibleGroups = Page
                .VisibleSubPages(HiddenFeatureState.ForceShow)
                .Select(descriptor => descriptor.GroupKey)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var (title, groupKey) in _groups)
                title.IsVisible = visibleGroups.Contains(groupKey);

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
            resetSub => _ = ResetPageAsync(resetSub));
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
        PageNavigationListBuilder.Select(_items, _viewModel.PageId, false);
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
