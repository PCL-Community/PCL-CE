using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Common;

namespace PCL.Views.Pages.Download;

public sealed partial class PageDownloadCompFavorites : MyPageRight, IPageView, IRefreshable
{
    private const string SelectBarAnimationKey = "CompFavorites Sidebar";

    private int _bottomBarShownCount;
    private bool _initialized;
    private bool _refreshed;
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
            inputInvoke: () => 0,
            autoRun: false);
        RefreshGroupCombo();
    }

    private void SyncGroupCards()
    {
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
            if (_bottomBarShownCount >= count)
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
        ViewModel.ClearSelectedItemsCommand.Execute(null);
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