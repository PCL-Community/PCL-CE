using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Common;

namespace PCL.Views.Pages.Download;

public sealed partial class PageDownloadCompFavorites : MyPageRight, IPageView, IRefreshable
{
    private const string SelectBarAnimationKey = "CompFavorites Sidebar";

    private readonly Dictionary<int, bool> _swipeOriginalStates = [];
    private readonly List<MyListItem> _swipeItems = [];

    private int _bottomBarShownCount;
    private bool _initialized;
    private bool _refreshed;
    private bool _swipeCandidate;
    private Point _swipePressPoint;
    private int _swipeRangeEnd;
    private int _swipeRangeStart;
    private int _swipeStartIndex = -1;
    private bool _swipeTargetChecked;
    private bool _isSwiping;
    private bool _updatingGroups;

    public PageDownloadCompFavorites()
    {
        InitializeComponent();
        DataContext = ViewModel;
        PanScroll = PanBack;

        PanSearchBox.Search += (_, _) => ApplySearch();
        HintGetFail.Cursor = new Cursor(StandardCursorType.Hand);
        Btn_ManageTargetFav.Click += (_, _) => ShowManageMenu();

        ViewModel.ContentChanged += SyncGroupCards;
        ViewModel.FoldersChanged += RefreshGroupCombo;
        ViewModel.SelectionChanged += RefreshSelectionBar;
        ViewModel.SearchReset += () => PanSearchBox.Text = string.Empty;

        KeyDown += OnPageKeyDown;
        PageEnter += OnPageEnter;
        AttachedToVisualTree += (_, _) => EnsureInitialized();

        PanContentList.AddHandler(
            InputElement.PointerPressedEvent,
            OnListPointerPressed,
            RoutingStrategies.Tunnel);
        PanContentList.AddHandler(
            InputElement.PointerMovedEvent,
            OnListPointerMoved,
            RoutingStrategies.Tunnel);
        PanContentList.AddHandler(
            InputElement.PointerReleasedEvent,
            OnListPointerReleased,
            RoutingStrategies.Tunnel);
        PanContentList.AddHandler(
            InputElement.PointerCaptureLostEvent,
            OnListPointerCaptureLost,
            RoutingStrategies.Tunnel);
    }

    public PageDownloadCompFavoritesViewModel ViewModel { get; } = new();

    private TranslateTransform SelectTransform => (TranslateTransform)CardSelect.RenderTransform!;

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        EnsureInitialized();
        ViewModel.RefreshFolders();
    }

    public override void OnNavigatedFrom()
    {
        CancelSwipe();
    }

    public void Refresh()
    {
        EnsureInitialized();
        ViewModel.RefreshFolders();
        _refreshed = true;
        ViewModel.Reload();
    }

    private void OnPageEnter()
    {
        EnsureInitialized();
        ViewModel.RefreshFolders();
        if (_refreshed && !ViewModel.NeedsReload())
            return;
        _refreshed = true;
        ViewModel.Reload();
    }

    private void EnsureInitialized()
    {
        if (_initialized)
            return;
        _initialized = true;
        var loader = ViewModel.EnsureLoader(autoCompleteOnFinish: false);
        PageLoaderInit(
            Load,
            PanLoad,
            PanContent,
            null,
            loader,
            finishedInvoke: _ => ViewModel.CompleteLoad(),
            inputInvoke: () => ViewModel.PrepareLoadInput(),
            autoRun: false);
        RefreshGroupCombo();
    }

    private void SyncGroupCards()
    {
        CancelSwipe();
        PanContentList.Children.Clear();
        if (!this.TryFindResource("FavoriteGroupTemplate", out var res)
            || res is not IDataTemplate template)
            return;
        foreach (var group in ViewModel.Groups)
        {
            if (template.Build(group) is not Control card)
                continue;
            card.DataContext = group;
            PanContentList.Children.Add(card);
        }
    }

    private void SearchRun(object? sender, EventArgs e)
    {
        if (!_initialized || ViewModel.IsLoading)
            return;
        ViewModel.SearchText = PanSearchBox.Text;
        ViewModel.RebuildGroups();
    }

    private void ApplySearch()
    {
        SearchRun(PanSearchBox, EventArgs.Empty);
    }

    private void RefreshGroupCombo()
    {
        _updatingGroups = true;
        try
        {
            ComboTargetFav.Items.Clear();
            foreach (var folder in ViewModel.Folders)
                ComboTargetFav.Items.Add(
                    new MyComboBoxItem
                    {
                        Content = folder.Name,
                        Tag = folder.Id
                    });
            if (ComboTargetFav.ItemCount > 0)
                ComboTargetFav.SelectedIndex = Math.Clamp(
                    ViewModel.SelectedFolderIndex,
                    0,
                    ComboTargetFav.ItemCount - 1);
        }
        finally
        {
            _updatingGroups = false;
        }
    }

    private void ComboTargetFav_Selected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingGroups)
            return;
        var index = ComboTargetFav.SelectedIndex;
        if (index < 0 || index == ViewModel.SelectedFolderIndex)
            return;
        ViewModel.SelectFolder(index);
    }

    private void HintGetFail_Click(object? sender, PointerReleasedEventArgs e)
    {
        ViewModel.ShowGetFailedCommand.Execute(null);
        e.Handled = true;
    }

    private void FavoriteItem_Loaded(object? sender, RoutedEventArgs e)
    {
        if (sender is not MyListItem { DataContext: FavoriteItemViewModel item } listItem)
            return;
        if (listItem.Tag is not null)
            return;

        listItem.Tag = item.Project;
        Tooltip.ShowWhenTrimmed(listItem.LabInfo);
        var noteRun = new Run
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0, 184, 148)),
            Text = item.NoteText
        };
        listItem.Inlines.Add(noteRun);
        item.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FavoriteItemViewModel.NoteText))
                noteRun.Text = item.NoteText;
        };

        var editNoteButton = new MyIconButton
        {
            SvgIcon = "lucide/pencil"
        };
        editNoteButton.SetLocalizedValue(
            ToolTip.TipProperty,
            "Download.Comp.Favorites.EditNote");
        editNoteButton.Click += (_, _) => ViewModel.EditNoteCommand.Execute(item.Project);

        var unfavoriteButton = new MyIconButton
        {
            SvgIcon = "lucide/heart-filled"
        };
        unfavoriteButton.SetLocalizedValue(
            ToolTip.TipProperty,
            "Download.Comp.Favorites.Action.Unfavorite");
        unfavoriteButton.Click += (_, _) => ViewModel.RemoveFavorite(item);
        listItem.Buttons = [editNoteButton, unfavoriteButton];

        listItem.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right)
                return;
            OnProjectClicked(item.Project);
            e.Handled = true;
        };
    }

    private void RefreshSelectionBar()
    {
        var count = ViewModel.SelectedItems.Count;
        var selected = count > 0;

        PanContentList.Margin = new Thickness(
            0d,
            0d,
            0d,
            ViewModel.ContentListBottomInset);

        if (AnimationService.IsSuspended)
        {
            AnimationService.CancelAnimationByName(SelectBarAnimationKey);
            _bottomBarShownCount = count;
            if (selected)
            {
                CardSelect.IsVisible = true;
                CardSelect.Opacity = 1d;
                SelectTransform.Y = -25d;
            }
            else
            {
                CardSelect.IsVisible = false;
                CardSelect.Opacity = 0d;
                SelectTransform.Y = -10d;
            }

            return;
        }

        if (selected)
        {
            if (_bottomBarShownCount >= count || (_isSwiping && _bottomBarShownCount > 0))
            {
                _bottomBarShownCount = count;
                return;
            }

            _bottomBarShownCount = count;
            CardSelect.IsVisible = true;
            AnimationService.Run(
                new List<IAnimation>
                {
                    new OpacityAnimation(CardSelect, 1d - CardSelect.Opacity, 60),
                    new TranslateYAnimation(
                        CardSelect,
                        -27d - SelectTransform.Y,
                        120,
                        ease: new FluentEaseOut(EasePower.Weak)),
                    new TranslateYAnimation(
                        CardSelect,
                        3d,
                        150,
                        120,
                        new FluentEaseInOut(EasePower.Weak)),
                    new TranslateYAnimation(
                        CardSelect,
                        -1d,
                        90,
                        270,
                        new FluentEaseInOut(EasePower.Weak))
                },
                SelectBarAnimationKey);
            return;
        }

        if (_bottomBarShownCount == 0)
            return;
        _bottomBarShownCount = 0;
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(CardSelect, -CardSelect.Opacity, 90),
                new TranslateYAnimation(
                    CardSelect,
                    -10d - SelectTransform.Y,
                    90,
                    ease: new FluentEaseIn(EasePower.Weak)),
                new ActionAnimation(() => CardSelect.IsVisible = false, true)
            },
            SelectBarAnimationKey);
    }

    private void Btn_FavoritesCancel_Clicked(object? sender, RouteEventArgs e)
    {
        ViewModel.CancelSelectedCommand.Execute(null);
    }

    private void Btn_FavoritesShare_Clicked(object? sender, RouteEventArgs e)
    {
        ViewModel.ShareSelectedCommand.Execute(null);
    }

    private void Btn_FavoritesDownload_Clicked(object? sender, RouteEventArgs e)
    {
        ViewModel.BatchDownloadCommand.Execute(null);
    }

    private void Btn_SelectCancel_Clicked(object? sender, RouteEventArgs e)
    {
        CancelSwipe();
        ViewModel.ClearSelectedItemsCommand.Execute(null);
    }

    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(PanContentList).Properties.IsLeftButtonPressed
            || IsPointerOnActionButton(e.Source as Visual))
            return;

        var pressedItem = FindListItem(e.Source as Visual);
        if (pressedItem is null)
            return;

        _swipeItems.Clear();
        _swipeItems.AddRange(
            PanContentList
                .GetVisualDescendants()
                .OfType<MyListItem>()
                .Where(item => item.IsEffectivelyVisible && item.DataContext is FavoriteItemViewModel));
        var index = _swipeItems.IndexOf(pressedItem);
        if (index < 0)
            return;

        _swipeCandidate = true;
        _isSwiping = false;
        _swipePressPoint = e.GetPosition(PanContentList);
        _swipeStartIndex = index;
        _swipeRangeStart = index;
        _swipeRangeEnd = index;
        _swipeTargetChecked = !pressedItem.Checked;
        _swipeOriginalStates.Clear();
        RecordSwipeOriginal(index);
    }

    private void OnListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_swipeCandidate)
            return;
        if (!e.GetCurrentPoint(PanContentList).Properties.IsLeftButtonPressed)
        {
            CancelSwipe();
            return;
        }

        var position = e.GetPosition(PanContentList);
        if (!_isSwiping)
        {
            if (Math.Abs(position.Y - _swipePressPoint.Y) < 5d
                && Math.Abs(position.X - _swipePressPoint.X) < 5d)
                return;

            _isSwiping = true;
            CardSelect.IsHitTestVisible = false;
            if (_swipeStartIndex >= 0 && _swipeStartIndex < _swipeItems.Count)
                _swipeItems[_swipeStartIndex].CancelPressState();
            e.Pointer.Capture(PanContentList);
        }

        var index = SwipeIndexAt(position);
        if (index >= 0)
            MoveSwipeTo(index);
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left)
            return;
        var wasSwiping = _isSwiping;
        ResetSwipeState();
        if (!wasSwiping)
            return;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnListPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_swipeCandidate && ReferenceEquals(e.Source, PanContentList))
            CancelSwipe();
    }

    private void MoveSwipeTo(int index)
    {
        if (_swipeItems.Count == 0)
            return;
        index = Math.Clamp(index, 0, _swipeItems.Count - 1);
        var newStart = Math.Min(_swipeStartIndex, index);
        var newEnd = Math.Max(_swipeStartIndex, index);

        for (var i = _swipeRangeStart; i <= _swipeRangeEnd; i++)
            if (i < newStart || i > newEnd)
                RestoreSwipeIndex(i);

        _swipeRangeStart = newStart;
        _swipeRangeEnd = newEnd;
        for (var i = newStart; i <= newEnd; i++)
        {
            RecordSwipeOriginal(i);
            _swipeItems[i].SetChecked(_swipeTargetChecked, false, true);
        }
    }

    private void RecordSwipeOriginal(int index)
    {
        if (index >= 0 && index < _swipeItems.Count && !_swipeOriginalStates.ContainsKey(index))
            _swipeOriginalStates[index] = _swipeItems[index].Checked;
    }

    private void RestoreSwipeIndex(int index)
    {
        if (index >= 0
            && index < _swipeItems.Count
            && _swipeOriginalStates.TryGetValue(index, out var original))
            _swipeItems[index].SetChecked(original, false, true);
    }

    private void CancelSwipe()
    {
        if (_isSwiping)
            foreach (var (index, original) in _swipeOriginalStates)
                if (index >= 0 && index < _swipeItems.Count)
                    _swipeItems[index].SetChecked(original, false, true);
        ResetSwipeState();
    }

    private void ResetSwipeState()
    {
        _swipeCandidate = false;
        _isSwiping = false;
        _swipeStartIndex = -1;
        _swipeRangeStart = 0;
        _swipeRangeEnd = 0;
        _swipeOriginalStates.Clear();
        _swipeItems.Clear();
        CardSelect.IsHitTestVisible = true;
    }

    private int SwipeIndexAt(Point point)
    {
        if (_swipeItems.Count == 0)
            return -1;

        var firstTop = double.PositiveInfinity;
        var lastBottom = double.NegativeInfinity;
        for (var i = 0; i < _swipeItems.Count; i++)
        {
            var item = _swipeItems[i];
            var origin = item.TranslatePoint(default, PanContentList);
            if (origin is null)
                continue;
            var top = origin.Value.Y;
            var bottom = top + item.Bounds.Height;
            if (top < firstTop) firstTop = top;
            if (bottom > lastBottom) lastBottom = bottom;
            if (point.Y >= top && point.Y <= bottom)
                return i;
        }

        if (point.Y < firstTop)
            return 0;
        if (point.Y > lastBottom)
            return _swipeItems.Count - 1;
        return -1;
    }

    private MyListItem? FindListItem(Visual? source)
    {
        for (var current = source;
             current is not null && !ReferenceEquals(current, PanContentList);
             current = current.GetVisualParent())
            if (current is MyListItem item && item.DataContext is FavoriteItemViewModel)
                return item;
        return null;
    }

    private bool IsPointerOnActionButton(Visual? source)
    {
        for (var current = source;
             current is not null && !ReferenceEquals(current, PanContentList);
             current = current.GetVisualParent())
            if (current is MyIconButton or MyIconTextButton)
                return true;
        return false;
    }

    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (Application.Current?.PlatformSettings?.HotkeyConfiguration.SelectAll
                .Any(gesture => gesture.Matches(e)) != true)
            return;
        ViewModel.SelectAllItemsCommand.Execute(null);
        e.Handled = true;
    }

    private static void OnProjectClicked(Comp.CompProject project)
    {
        try
        {
            PageRouter.Navigate(
                PageIds.CompDetail,
                null,
                new CompDetailParameter(
                    project,
                    project.Type,
                    null,
                    Comp.CompLoaderType.Any));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "打开收藏资源详情失败");
        }
    }

    private void ShowManageMenu()
    {
        var items = new List<MyMenuItem>();

        AddItem(
            "Download.Comp.Favorites.Menu.Share",
            "lucide/share-2",
            () => ViewModel.ShareCurrentFolderCommand.Execute(null));
        AddItem(
            "Download.Comp.Favorites.Menu.Import",
            "lucide/circle-plus",
            () => ViewModel.ImportFavoritesCommand.Execute(null));
        AddItem(
            "Download.Comp.Favorites.Menu.New",
            "lucide/folder-plus",
            () => ViewModel.NewFolderCommand.Execute(null));
        AddItem(
            "Download.Comp.Favorites.Menu.Rename",
            "lucide/pencil",
            () => ViewModel.RenameFolderCommand.Execute(null));
        AddItem(
            "Download.Comp.Favorites.Menu.Delete",
            "lucide/trash-2",
            () => ViewModel.DeleteFolderCommand.Execute(null));

        var menu = new ContextMenu
        {
            ItemsSource = items
        };
        menu.Open(Btn_ManageTargetFav);
        return;

        void AddItem(string headerKey, string icon, Action action)
        {
            var item = new MyMenuItem
            {
                Header = Lang.Text(headerKey),
                SvgIcon = icon
            };
            item.Click += (_, _) => action();
            items.Add(item);
        }
    }
}