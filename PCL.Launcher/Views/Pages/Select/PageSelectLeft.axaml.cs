using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Common;

namespace PCL.Views.Pages.Select;

/// <summary>
/// Minecraft 文件夹选择页左栏：文件夹的排序、拖拽、重命名、增删与切换。 显示名不允许包含 <c>&gt;</c> 与 <c>|</c>（它们是
/// <see cref="States.Game" /> 中文件夹列表的分隔符）， 新增与重命名都走带校验规则的输入弹窗。
/// </summary>
public partial class PageSelectLeft : MyPageLeft, IRefreshable
{
    private readonly List<(GameFolders.McFolder Folder, MyListItem Item)> _rows = [];

    private bool _isBuilding;
    private bool _refreshed;

    public PageSelectLeft()
    {
        InitializeComponent();
        AnimatedControl = PanList;
        DataContext = ViewModel;
        GameFolders.McFolderListLoader.PreviewFinish += _ => Dispatcher.UIThread.Post(RefreshList);
        AttachedToVisualTree += (_, _) => RefreshOnNavigate();
        DetachedFromVisualTree += (_, _) =>
        {
            _refreshed = false;
            EndDrag(false);
        };
        InitializeDrag();
    }

    public PageSelectLeftViewModel ViewModel { get; } = new();

    public void Refresh()
    {
        RefreshCurrent();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        RefreshOnNavigate();
    }

    public override void OnNavigatedFrom()
    {
    }

    private void RefreshOnNavigate()
    {
        if (_refreshed)
            return;
        _refreshed = true;

        // 页面可能是在文件夹加载器完成前被切走；重新进入时必须重建，
        // 不能只在 IsFirstLoad 时构建一次。
        if (GameFolders.McFolderListLoader.State is LoadState.Waiting
            or LoadState.Failed
            or LoadState.Aborted)
            GameFolders.McFolderListLoader.Start(null, true);
        McFolderListUi();
    }

    private void RefreshList()
    {
        if (_refreshed)
            McFolderListUi();
    }

    private void McFolderListUi()
    {
        var rebuilt = false;
        try
        {
            if (!ViewModel.RefreshFolders())
                return;

            rebuilt = true;
            EndDrag(false);
            _isBuilding = true;
            PanList.Children.Clear();
            _rows.Clear();

            PanList.Children.Add(CreateSectionTitle("Select.Folder.ListTitle"));
            foreach (var folder in ViewModel.Folders)
                PanList.Children.Add(CreateFolderItem(folder));

            PanList.Children.Add(CreateSectionTitle("Select.Folder.AddOrImport"));
            if (ViewModel.CanCreateFolder)
                PanList.Children.Add(
                    CreateActionItem(
                        "Select.Folder.CreateNew.Title",
                        "lucide/folder-plus",
                        "Select.Folder.CreateNew.ToolTip",
                        PageSelectLeftViewModel.CreateFolder));
            PanList.Children.Add(
                CreateActionItem(
                    "Select.Folder.AddExisting.Title",
                    "lucide/folder-input",
                    "Select.Folder.AddExisting.ToolTip",
                    () => _ = ViewModel.AddExistingFolderAsync()));
            PanList.Children.Add(
                CreateActionItem(
                    "Select.Folder.ImportModpack.Title",
                    "lucide/package-plus",
                    "Select.Folder.ImportModpack.ToolTip",
                    () => { _ = PageSelectLeftViewModel.InstallModpack(); }));
            PanList.Children.Add(
                new Border
                {
                    Height = 10
                });

            foreach (var (folder, item) in _rows)
                item.Checked = folder.Location == ViewModel.SelectedFolder?.Location;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "构建 Minecraft 文件夹列表 UI 出错");
        }
        finally
        {
            _isBuilding = false;
            // 只有文件夹列表或选中项确实变化时才触发实例列表刷新，
            // 避免每次导航重建都重复启动加载器。
            if (rebuilt)
                PageSelectLeftViewModel.ReloadInstanceList();
        }
    }

    private Control CreateFolderItem(GameFolders.McFolder folder)
    {
        var item = new MyListItem
        {
            Type = MyListItem.CheckType.RadioBox,
            IsScaleAnimationEnabled = false,
            MinPaddingRight = 30,
            Title = folder.DisplayName,
            Info = folder.Location,
            Height = 40,
            Opacity = folder.Equals(_returningFolder) ? DraggedRowOpacity : 1d,
            Tag = folder
        };
        LocalizedText.TryBind(item, "Title", () => folder.DisplayName);
        item.Changed += (sender, e) => FolderChanged((MyListItem)sender, e);
        AttachDragHandlers(item, folder);

        var contextMenu = CreateContextMenu(folder);
        item.ContextMenu = contextMenu;
        ContextMenuHelper.Attach(item, () => contextMenu);
        var menu = new MyIconButton
        {
            SvgIcon = "lucide/settings",
            LogoScale = 1.1
        };
        menu.Click += (_, _) => contextMenu.Open(item);
        item.Buttons = [menu];

        _rows.Add((folder, item));
        LauncherCommon.Log(
            $"[Minecraft] 有效的 Minecraft 文件夹：{folder.DisplayName} > {folder.Location}");
        return item;
    }

    private static TextBlock CreateSectionTitle(string titleKey)
    {
        var title = new TextBlock();
        title.Classes.Add("SectionTitle");
        title.SetLocalizedValue(TextBlock.TextProperty, titleKey);
        return title;
    }

    private static Control CreateActionItem(
        string titleKey,
        string svgIcon,
        string toolTipKey,
        Action action)
    {
        var item = new MyListItem
        {
            Type = MyListItem.CheckType.Clickable,
            IsScaleAnimationEnabled = false,
            Height = 34,
            LogoScale = 0.9,
            SvgIcon = svgIcon
        };
        item.SetLocalizedValue(MyListItem.TitleProperty, titleKey);
        item.SetLocalizedValue(ToolTip.TipProperty, toolTipKey);
        ToolTip.SetPlacement(item, PlacementMode.Right);
        item.Click += (_, _) => action();
        return item;
    }

    #region 右键菜单

    private ContextMenu CreateContextMenu(GameFolders.McFolder folder)
    {
        var items = new List<MyMenuItem>();

        if (folder.Type == GameFolders.McFolder.Types.RenamedOriginal)
            AddItem(
                "Select.Folder.RestoreName",
                "lucide/rotate-ccw",
                () => PageSelectLeftViewModel.RestoreName(folder));
        AddItem(
            "Select.Folder.Rename",
            "lucide/pencil",
            () => _ = ViewModel.RenameFolderAsync(folder));
        var canMoveUp = PageSelectLeftViewModel.CanMoveUp(folder);
        AddItem(
            "Select.Folder.MoveUp",
            "lucide/move-up",
            () => PageSelectLeftViewModel.MoveUp(folder),
            canMoveUp,
            canMoveUp);
        var canMoveDown = PageSelectLeftViewModel.CanMoveDown(folder);
        AddItem(
            "Select.Folder.MoveDown",
            "lucide/move-down",
            () => PageSelectLeftViewModel.MoveDown(folder),
            canMoveDown,
            canMoveDown);
        AddItem(
            "Common.Action.Open",
            "lucide/folder-open",
            () => PageSelectLeftViewModel.OpenFolder(folder));
        AddItem(
            "Common.Action.Refresh",
            "lucide/refresh-cw",
            () => PageSelectLeftViewModel.RefreshFolder(folder));
        if (folder.Type == GameFolders.McFolder.Types.Custom)
            AddItem(
                "Select.Folder.RemoveFromList",
                "lucide/list-x",
                () => _ = ViewModel.RemoveFolderAsync(folder));
        AddItem(
            PageSelectLeftViewModel.GetDeleteMenuKey(folder),
            "lucide/trash-2",
            () => _ = ViewModel.DeleteFolderAsync(folder));

        var menu = new ContextMenu
        {
            ItemsSource = items
        };
        menu.Classes.Add("NoScroll");
        return menu;

        void AddItem(
            string headerKey,
            string svgIcon,
            Action action,
            bool enabled = true,
            bool visible = true)
        {
            var item = new MyMenuItem
            {
                SvgIcon = svgIcon,
                IsEnabled = enabled,
                IsVisible = visible
            };
            item.SetLocalizedValue(MenuItem.HeaderProperty, headerKey);
            item.Click += (_, _) => action();
            items.Add(item);
        }
    }

    #endregion

    #region 拖拽排序

    private const double DragThreshold = 6d;
    private const double DraggedRowOpacity = 0.35d;
    private const int ReturnDuration = 220;

    private MyListItem? _pressItem;
    private GameFolders.McFolder? _pressFolder;
    private Point _pressOrigin;
    private DragSession? _drag;
    private GameFolders.McFolder? _returningFolder;

    private void InitializeDrag()
    {
        DragGhost.PlacementTarget = PanScroll;
        AddHandler(PointerMovedEvent, OnDragPointerMoved, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnDragPointerReleased, handledEventsToo: true);
        PanScroll.PointerCaptureLost += (_, _) => EndDrag(false);
        PanScroll.ScrollChanged += (_, _) =>
        {
            if (_drag is { } drag)
                UpdateDropTarget(drag);
        };
    }

    private void AttachDragHandlers(MyListItem item, GameFolders.McFolder folder)
    {
        item.PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(item);
            if (_drag is not null
                || _returningFolder is not null
                || e.Pointer.Type == PointerType.Touch
                || !point.Properties.IsLeftButtonPressed
                || (e.Source as Visual)?.FindAncestorOfType<MyIconButton>(true) is not null)
                return;
            (_pressItem, _pressFolder, _pressOrigin) = (item, folder, point.Position);
        };
    }

    private void OnDragPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_drag is { } drag)
        {
            drag.Position = e.GetPosition(PanScroll);
            MoveGhost(drag.Position - drag.GrabOffset);
            UpdateDropTarget(drag);
            e.Handled = true;
            return;
        }

        if (_pressItem is not { } item || _pressFolder is not { } folder)
            return;
        var point = e.GetCurrentPoint(item);
        if (!point.Properties.IsLeftButtonPressed)
            ClearPress();
        else if (Math.Abs(point.Position.X - _pressOrigin.X) >= DragThreshold
                 || Math.Abs(point.Position.Y - _pressOrigin.Y) >= DragThreshold)
            BeginDrag(item, folder, e);
    }

    private void OnDragPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        ClearPress();
        if (_drag is null)
            return;
        e.Handled = true;
        EndDrag(true);
    }

    private void BeginDrag(MyListItem item, GameFolders.McFolder folder, PointerEventArgs e)
    {
        ClearPress();
        var size = item.Bounds.Size;
        DragGhostItem.Width = size.Width;
        DragGhostItem.Height = size.Height;
        DragGhostItem.Title = item.Title;
        DragGhostItem.Info = item.Info;
        DragGhostItem.FontSize = item.FontSize;
        DragGhostItem.MinPaddingRight = item.MinPaddingRight;
        DragGhostItem.SetChecked(item.Checked, false, false);

        var position = e.GetPosition(PanScroll);
        _drag = new DragSession(
            item,
            folder,
            e.Pointer,
            position - (item.TranslatePoint(default, PanScroll) ?? default))
        {
            Position = position
        };
        item.Opacity = DraggedRowOpacity;
        MoveGhost(position - _drag.GrabOffset);
        DragGhost.IsOpen = true;
        e.Pointer.Capture(PanScroll);
        UpdateDropTarget(_drag);
    }

    private void MoveGhost(Point rowOrigin)
    {
        DragGhost.HorizontalOffset = rowOrigin.X;
        DragGhost.VerticalOffset = rowOrigin.Y;
    }

    private Action<double> PrepareGhostReturn(Point from, Point to)
    {
        var delta = to - from;
        var card = new Rect(from, new Size(DragGhostItem.Width, DragGhostItem.Height));
        var path = card.Union(card.Translate(delta));
        var surface = path.Inflate(DragGhostCard.Margin);
        var screenBounds = new PixelRect(
            PanScroll.PointToScreen(surface.TopLeft),
            PanScroll.PointToScreen(surface.BottomRight));

        // Use a stationary popup only if the entire return fits on one display at the same scale.
        if (TopLevel.GetTopLevel(PanScroll) is not { } owner
            || TopLevel.GetTopLevel(DragGhostCard)?.RenderScaling != owner.RenderScaling
            || owner.Screens?.ScreenFromPoint(screenBounds.TopLeft)?.Bounds.Contains(screenBounds) != true)
            return progress => MoveGhost(from + delta * progress);

        DragGhost.Width = surface.Width;
        DragGhost.Height = surface.Height;
        var start = from - path.TopLeft;
        var transform = new TranslateTransform(start.X, start.Y);
        DragGhostCard.RenderTransform = transform;
        MoveGhost(path.TopLeft);
        return progress =>
        {
            transform.X = start.X + delta.X * progress;
            transform.Y = start.Y + delta.Y * progress;
        };
    }

    private void UpdateDropTarget(DragSession drag)
    {
        drag.Target = HitTestDropTarget(drag);
        DropIndicator.IsVisible = drag.Target is not null;
        if (drag.Target is not { } target)
            return;
        var row = target.Item.Bounds;
        DropIndicator.Width = row.Width;
        Canvas.SetLeft(DropIndicator, row.X);
        Canvas.SetTop(
            DropIndicator,
            (target.After ? row.Bottom : row.Top) - DropIndicator.Height / 2d);
    }

    private DropTarget? HitTestDropTarget(DragSession drag)
    {
        if (!new Rect(PanScroll.Bounds.Size).Contains(drag.Position)
            || PanScroll.TranslatePoint(drag.Position, PanList) is not { } point)
            return null;
        foreach (var (folder, item) in _rows)
        {
            var bounds = item.Bounds;
            if (point.Y >= bounds.Top && point.Y < bounds.Bottom)
                return item == drag.Item
                    ? null
                    : new DropTarget(folder, item, point.Y >= bounds.Center.Y);
        }

        return null;
    }

    private void EndDrag(bool commit)
    {
        ClearPress();
        if (_drag is not { } drag)
            return;
        _drag = null;
        DropIndicator.IsVisible = false;
        if (drag.Pointer.Captured == PanScroll)
            drag.Pointer.Capture(null);

        if (commit && drag.Target is { } target)
            try
            {
                if (PageSelectLeftViewModel.InsertFolder(drag.Folder, target.Folder, target.After))
                    MoveRow(drag.Item, target.Item, target.After);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    Lang.Text("Select.Folder.Error.DragDrop"),
                    LauncherLogLevel.Feedback,
                    userSummary: Lang.Text("Select.Folder.Error.DragDrop"));
            }

        PanList.UpdateLayout();
        var from = drag.Position - drag.GrabOffset;
        if (!DragGhost.IsOpen || AnimationService.IsInstant
            || drag.Item.TranslatePoint(default, PanScroll) is not { } to || to == from)
        {
            FinishReturn();
            return;
        }

        var move = PrepareGhostReturn(from, to);
        var progress = 0d;
        _returningFolder = drag.Folder;
        AnimationService.Run(
            new List<IAnimation>
            {
                new DoubleAnimation(
                    delta => move(progress += delta),
                    1d,
                    ReturnDuration,
                    ease: new FluentEaseOut()),
                new ActionAnimation(FinishReturn, true)
            },
            "PageSelectLeft DragReturn");

        void FinishReturn()
        {
            DragGhost.IsOpen = false;
            DragGhost.ClearValue(WidthProperty);
            DragGhost.ClearValue(HeightProperty);
            DragGhostCard.RenderTransform = null;
            _returningFolder = null;
            drag.Item.Opacity = 1d;
            foreach (var (_, item) in _rows)
                item.Opacity = 1d;
        }
    }

    private void ClearPress()
    {
        _pressItem = null;
        _pressFolder = null;
    }

    private void MoveRow(MyListItem source, MyListItem target, bool after)
    {
        var index = _rows.FindIndex(row => row.Item == source);
        if (index < 0 || !PanList.Children.Contains(target))
            return;
        var row = _rows[index];
        _rows.RemoveAt(index);
        _rows.Insert(_rows.FindIndex(r => r.Item == target) + (after ? 1 : 0), row);
        PanList.Children.Remove(source);
        PanList.Children.Insert(PanList.Children.IndexOf(target) + (after ? 1 : 0), source);
    }

    private readonly record struct DropTarget(
        GameFolders.McFolder Folder,
        MyListItem Item,
        bool After);

    private sealed record DragSession(
        MyListItem Item,
        GameFolders.McFolder Folder,
        IPointer Pointer,
        Vector GrabOffset)
    {
        public Point Position { get; set; }
        public DropTarget? Target { get; set; }
    }

    #endregion

    #region 文件夹操作

    public static void RefreshCurrent()
    {
        PageSelectLeftViewModel.RefreshCurrent();
    }

    public static void RefreshCurrent(string folder)
    {
        PageSelectLeftViewModel.RefreshCurrent(folder);
    }

    public static void AddFolder(string folderPath, string displayName, bool showHint)
    {
        PageSelectLeftViewModel.AddFolder(folderPath, displayName, showHint);
    }

    private void FolderChanged(MyListItem sender, RouteEventArgs e)
    {
        if (_isBuilding || !e.raiseByMouse || !sender.Checked)
            return;
        if (sender.Tag is not GameFolders.McFolder folder)
            return;
        if (folder.Location == GameFolders.mcFolderSelected)
            return;

        if (ViewModel.SelectFolder(folder))
            return;

        _isBuilding = true;
        foreach (var (rowFolder, item) in _rows)
            item.Checked = rowFolder.Location == GameFolders.mcFolderSelected;
        _isBuilding = false;
        e.handled = true;
    }

    #endregion
}
