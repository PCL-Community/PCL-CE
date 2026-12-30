using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.UI.Dialogs;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Setup;

/// <summary>
/// 反馈页：从 GitHub Issues 拉取社区反馈并按仓库标签状态分组展示；点击条目查看详情并可跳转原帖。 数据分组与行内容由
/// <see cref="PageSetupFeedbackViewModel" /> 负责。
/// </summary>
public partial class PageSetupFeedback : MyPageRight, IRefreshable
{
    private const string IssuesUrl =
        $"https://github.com/{PageSetupFeedbackViewModel.Repository}/issues";

    private readonly Loading.LoaderTask<bool, List<FeedbackItem>> _loader;
    private bool _loaded;
    private (string Id, Vector Offset)? _returnPosition;

    public PageSetupFeedback()
    {
        InitializeComponent();
        PanScroll = PanBack;
        DataContext = ViewModel;

        _loader = new Loading.LoaderTask<bool, List<FeedbackItem>>(
            "FeedbackList",
            LoadFeedbackList);
        BtnManageOpen.Click += (_, _) => Basics.OpenPath(IssuesUrl);

        Loaded += (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            PageLoaderInit(Load, PanLoad, PanContent, PanInfo, _loader, _ => RefreshList());
        };
    }

    public PageSetupFeedbackViewModel ViewModel { get; } = new();

    public void Refresh()
    {
        PageLoaderRestart();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        if (_returnPosition is { } position)
        {
            ClearReturnPosition();
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (!IsEffectivelyVisible
                        || Navigation.Current.SubPage != SubPageIds.SetupFeedback)
                        return;
                    if (!DialogService.Instance.HasPending)
                        PanContent
                            .GetVisualDescendants()
                            .OfType<MyListItem>()
                            .FirstOrDefault(item => item.Tag is SetupFeedbackItemRow row
                                && row.Feedback.Id == position.Id)
                            ?.Focus();
                    PanBack.Offset = position.Offset;
                },
                DispatcherPriority.Input);
            return;
        }

        PanBack.ScrollToHome();
        if (!_loaded) return;
        if (_loader.State is LoadState.Finished or LoadState.Failed)
            PageLoaderRestart(null, false);
    }

    private void OnNavigationChanged(PageLocation location)
    {
        if (location.SubPage != SubPageIds.SetupFeedback
            && PageRegistry.TabOfPage(location.Page) is not null)
            ClearReturnPosition();
    }

    private void ClearReturnPosition()
    {
        Navigation.Navigated -= OnNavigationChanged;
        _returnPosition = null;
    }

    private static void LoadFeedbackList(Loading.LoaderTask<bool, List<FeedbackItem>> task)
    {
        task.output = PageSetupFeedbackViewModel.FetchFeedbackList();
    }

    private void RefreshList()
    {
        ViewModel.SetItems(_loader.output);
    }

    private void FeedbackItem_Click(object? sender, PointerReleasedEventArgs? e)
    {
        if (_returnPosition is not null
            || sender is not MyListItem { Tag: SetupFeedbackItemRow row })
            return;
        try
        {
            var offset = PanBack.Offset;
            Navigation.GoTo(
                new PageLocation(PageIds.FeedbackDetail, null),
                new FeedbackDetailParameter(row.Feedback, row.StatusKey));
            if (Navigation.Current.Page != PageIds.FeedbackDetail) return;
            _returnPosition = (row.Feedback.Id, offset);
            Navigation.Navigated += OnNavigationChanged;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "显示反馈详情失败");
        }
    }
}