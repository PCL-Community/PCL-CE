using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using PCL.Core.App.Localization;
using PCL.InstanceCategories;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.Views.Pages.Instance;
using PCL.Views.Shell;

namespace PCL.Views.Pages.Select;

/// <summary>实例选择页右栏：把视图模型的分组渲染为卡片。</summary>
public partial class PageSelectRight : MyPageRight, IRefreshable, IShellShortcutTarget
{
    private const double RowHeight = 42d;
    private const int NormalDelay = 75;
    private const int QuickDelay = 50;

    /// <summary>重建列表后保持用户的折叠状态。</summary>
    private readonly Dictionary<string, bool> _collapsedGroups = [];

    private bool _isLoadInitialized;

    private bool _isRefreshing;
    private DateTime _lastInputTime = DateTime.MinValue;
    private bool _refreshed;
    private DispatcherTimer? _reloadTimer;

    /// <summary>仅供 XAML 编译器使用（编译绑定需要无参构造函数）。</summary>
    [Obsolete("仅供 XAML 编译器使用，请通过依赖注入创建页面。", true)]
    public PageSelectRight()
    {
        throw new NotSupportedException();
    }

    [ActivatorUtilitiesConstructor]
    public PageSelectRight(PageSelectRightViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Current = this;
        PanScroll = PanBack;
        DataContext = ViewModel;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PageSelectRightViewModel.Groups))
                RenderGroups();
            else if (e.PropertyName is nameof(PageSelectRightViewModel.IsSortDescending)
                     or nameof(PageSelectRightViewModel.ShowEmptyCategories))
                UpdateToggleButtons();
        };
        UpdateToggleButtons();
        PanVerSearchBox.SetLocalizedValue(
            MySearchBox.HintTextProperty,
            "Select.Instance.Search.Hint");
        PanVerSearchBox.SetLocalizedValue(ToolTip.TipProperty, "Select.Instance.Search.ToolTip");
        PanVerSearchBox.TextChanged += (_, _) => OnSearchTextChanged();
        DetachedFromVisualTree += (_, _) => StopReloadTimer();
        EnsureLoaderInitialized();
        PageEnter += OnPageEnter;
    }

    public static PageSelectRight? Current { get; private set; }

    public PageSelectRightViewModel ViewModel { get; }

    public bool ShowHidden
    {
        get => ViewModel.ShowHidden;
        set => ViewModel.ShowHidden = value;
    }

    public void Refresh()
    {
        RefreshInstances(true);
    }

    public bool ToggleHiddenInstances()
    {
        ViewModel.ShowHidden = !ViewModel.ShowHidden;
        return true;
    }

    public bool LaunchGame()
    {
        return false;
    }

    private void EnsureLoaderInitialized()
    {
        if (_isLoadInitialized)
            return;
        _isLoadInitialized = true;
        PageLoaderInit(
            Load,
            PanLoad,
            PanAllBack,
            null,
            InstanceList.mcInstanceListLoader,
            _ => ViewModel.RefreshGroups(),
            () => GameFolders.mcFolderSelected ?? "",
            false);
    }

    /// <summary>
    /// PageOnEnter 会先触发 PageEnter，再根据加载器状态决定显示内容还是加载环。 因此必须在这里完成加载器初始化与刷新，不能等到
    /// OnNavigatedTo。
    /// </summary>
    private void OnPageEnter()
    {
        EnsureLoaderInitialized();
        RefreshOnNavigate();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        EnsureLoaderInitialized();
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

        var force =
            InstanceList.mcInstanceListLoader.State is LoadState.Failed or LoadState.Aborted;
        PageSelectRightViewModel.RefreshInstances(force);
        PanBack.ScrollToHome();
    }

    public static void RefreshInstances(bool force)
    {
        PageSelectRightViewModel.RefreshInstances(force);
    }

    #region 搜索

    private void OnSearchTextChanged()
    {
        ViewModel.SearchText = PanVerSearchBox.Text?.Trim() ?? "";
        _lastInputTime = DateTime.Now;
        _isRefreshing = false;

        _reloadTimer ??= CreateReloadTimer();
        var target = string.IsNullOrWhiteSpace(PanVerSearchBox.Text) ? QuickDelay : NormalDelay;
        if (Math.Abs(_reloadTimer.Interval.TotalMilliseconds - target) > 0.5d)
            _reloadTimer.Interval = TimeSpan.FromMilliseconds(target);
        if (!_reloadTimer.IsEnabled)
            _reloadTimer.Start();
    }

    private DispatcherTimer CreateReloadTimer()
    {
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(NormalDelay)
        };
        timer.Tick += (_, _) =>
        {
            var elapsed = (DateTime.Now - _lastInputTime).TotalMilliseconds;
            if (elapsed < timer.Interval.TotalMilliseconds
                || InstanceList.mcInstanceListLoader.State != LoadState.Finished
                || _isRefreshing)
                return;

            _isRefreshing = true;
            Dispatcher.UIThread.Post(() =>
            {
                ViewModel.RefreshGroups();
                _isRefreshing = false;
            });
            timer.Stop();
        };
        return timer;
    }

    private void StopReloadTimer()
    {
        if (_reloadTimer is not null)
        {
            _reloadTimer.Stop();
            _reloadTimer = null;
        }

        _isRefreshing = false;
        _refreshed = false;
    }

    #endregion

    #region 列表构建

    private void UpdateToggleButtons()
    {
        BtnSortDirection.SvgIcon = ViewModel.IsSortDescending
            ? "lucide/arrow-down-wide-narrow"
            : "lucide/arrow-up-narrow-wide";
        BtnSortDirection.SetLocalizedValue(
            ToolTip.TipProperty,
            "Select.Instance.Sort.AscendingOrDescending");

        BtnShowEmptyCategories.SvgIcon =
            ViewModel.ShowEmptyCategories ? "lucide/eye" : "lucide/eye-off";
        BtnShowEmptyCategories.SetLocalizedValue(
            ToolTip.TipProperty,
            "Select.Instance.Category.EmptyShownOrHidden");
    }

    private void RenderGroups()
    {
        try
        {
            PanMain.Children.Clear();
            var virtualize = ViewModel.Groups.Sum(group => group.Instances.Count) > 12;
            foreach (var group in ViewModel.Groups)
                PanMain.Children.Add(CreateGroupCard(group, virtualize));

            if (PanMain.Children is [MyCard { IsSwapped: true } onlyCard])
                onlyCard.IsSwapped = false;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Instance.Error.UiUpdate"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Select.Instance.Error.UiUpdate"));
        }
    }

    private MyCard CreateGroupCard(InstanceGroup group, bool virtualize)
    {
        var card = new MyCard
        {
            Margin = new Thickness(0d, 0d, 0d, 15d)
        };
        LocalizedText.Bind(
            card,
            MyCard.TitleProperty,
            () => PageSelectRightViewModel.FormatGroupTitle(group));

        var stack = new StackPanel
        {
            Margin = new Thickness(20d, MyCard.SwapedHeight, 18d, 0d),
            VerticalAlignment = VerticalAlignment.Top,
            Tag = group.Instances
        };
        card.Children.Add(stack);
        card.SwapControl = stack;
        card.InstallMethod = panel =>
        {
            switch (group.Instances.Count)
            {
                case 0:
                    panel.Children.Add(CreateEmptyCategoryHint());
                    break;
                case > 1 when virtualize:
                    panel.Children.Add(
                        new InstanceRows(this)
                        {
                            ClipToBounds = false,
                            ItemsPanel =
                                new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
                            MinHeight = group.Instances.Count * RowHeight,
                            ItemsSource = group.Instances
                        });
                    break;
                default:
                    foreach (var instance in group.Instances)
                    {
                        var item = CreateInstanceItem();
                        BindInstance(item, instance);
                        panel.Children.Add(item);
                    }

                    break;
            }
        };

        if (_collapsedGroups.GetValueOrDefault(group.Key, group.IsCollapsedByDefault))
            card.IsSwapped = true;
        else
            MyCard.StackInstall(ref stack, card.InstallMethod);
        card.Swap += (_, _) => _collapsedGroups[group.Key] = card.IsSwapped;

        if (group.Category is { } category)
            card.Children.Add(CreateCategoryMenuButton(category));
        return card;
    }

    private static TextBlock CreateEmptyCategoryHint()
    {
        var hint = new TextBlock
        {
            Margin = new Thickness(2d, 2d, 2d, 0d),
            TextWrapping = TextWrapping.Wrap
        };
        hint.SetLocalizedValue(TextBlock.TextProperty, "Select.Instance.Category.Empty");
        ContainerTheme.BindDynamic(hint, TextBlock.ForegroundProperty, "ColorBrushGray3");
        return hint;
    }

    private MyIconButton CreateCategoryMenuButton(InstanceCategory category)
    {
        var button = new MyIconButton
        {
            Width = 26d,
            Height = 26d,
            Margin = new Thickness(0d, 7d, 36d, 0d),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            SvgIcon = "lucide/settings-2"
        };
        button.SetLocalizedValue(ToolTip.TipProperty, "Select.Instance.Category.Manage");
        // 避免触发卡片折叠。
        button.PointerPressed += (_, e) => e.Handled = true;
        button.Click += (_, _) => OpenMenu(
            button,
            CreateMenuItem(
                "Select.Instance.Category.Rename",
                "lucide/pencil",
                () => _ = ViewModel.RenameCategoryAsync(category)),
            CreateMenuItem(
                "Select.Instance.Category.Delete",
                "lucide/trash-2",
                () => _ = ViewModel.DeleteCategoryAsync(category)));
        return button;
    }

    private static void OpenMenu(Control anchor, params Control[] items)
    {
        new ContextMenu
        {
            ItemsSource = items
        }.Open(anchor);
    }

    private static MyMenuItem CreateMenuItem(string headerKey, string icon, Action action)
    {
        var item = new MyMenuItem
        {
            Header = Lang.Text(headerKey),
            SvgIcon = icon,
            MaxWidth = 240d
        };
        item.Click += (_, _) => action();
        return item;
    }

    private sealed class InstanceRows(PageSelectRight page) : ItemsControl
    {
        protected override Type StyleKeyOverride => typeof(ItemsControl);

        protected override Control CreateContainerForItemOverride(
            object? item,
            int index,
            object? recycleKey)
        {
            return page.CreateInstanceItem();
        }

        protected override void PrepareContainerForItemOverride(
            Control container,
            object? item,
            int index)
        {
            if (container is MyListItem row && item is McInstance instance)
                page.BindInstance(row, instance);
        }
    }

    private MyListItem CreateInstanceItem()
    {
        var row = new MyListItem
        {
            Height = RowHeight,
            Type = MyListItem.CheckType.Clickable
        };
        row.Click += (_, _) => ViewModel.SelectInstance((McInstance)row.Tag!);
        row.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(row).Properties.IsRightButtonPressed)
                PageSelectRightViewModel.OpenInstanceSettings((McInstance)row.Tag!);
        };
        row.SetDeferredButtons(() => CreateInstanceButtons(row));
        return row;
    }

    private void BindInstance(MyListItem row, McInstance instance)
    {
        row.Tag = instance;
        row.Title = instance.Name;
        InstanceVersionItem.BindDescription(row, () => instance.Desc);

        var info = instance.Info;
        var tags = new List<string>
        {
            McInstanceInfo.GetVanillaNameDisplay(info.VanillaName)
        };
        if (info.HasForge)
            tags.Add("Forge" + McInstanceInfo.FormatVersion(info.Forge));
        else if (info.HasNeoForge)
            tags.Add("NeoForge" + McInstanceInfo.FormatVersion(info.NeoForge));
        else if (info.HasCleanroom)
            tags.Add("Cleanroom" + McInstanceInfo.FormatVersion(info.Cleanroom));
        else if (info.HasLabyMod)
            tags.Add("LabyMod" + McInstanceInfo.FormatVersion(info.LabyMod));
        else if (info.HasQuilt)
            tags.Add("Quilt" + McInstanceInfo.FormatVersion(info.Quilt));
        else if (info.HasFabric)
            tags.Add("Fabric" + McInstanceInfo.FormatVersion(info.Fabric));
        if (info.HasLiteLoader)
            tags.Add("LiteLoader");
        if (info.HasOptiFine)
            tags.Add("OptiFine" + McInstanceInfo.FormatVersion(info.OptiFine));
        if (row.PlainTags is not { } previousTags || !tags.SequenceEqual(previousTags))
            row.PlainTags = tags;

        try
        {
            row.Logo = instance.Logo.EndsWith(Path.Combine("PCL", "Logo.png"))
                ? Path.Combine(instance.PathInstance, "PCL", "Logo.png")
                : instance.Logo;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Instance.Error.IconLoad"),
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Select.Instance.Error.IconLoad"));
            row.Logo = LauncherPaths.ImageRoot + "Blocks/RedstoneBlock.png";
        }

        if (row.Buttons is MyIconButton[] buttons)
            UpdateInstanceButtons(instance, buttons[0], buttons[^1]);
    }

    private MyIconButton[] CreateInstanceButtons(MyListItem row)
    {
        McInstance CurrentInstance()
        {
            return (McInstance)row.Tag!;
        }

        var btnStar = new MyIconButton
        {
            LogoScale = 1.1d
        };
        btnStar.Click += (_, _) => ViewModel.ToggleFavorite(CurrentInstance());

        var btnOpenFolder = new MyIconButton
        {
            LogoScale = 1.1d,
            SvgIcon = "lucide/folder-open"
        };
        btnOpenFolder.SetLocalizedValue(ToolTip.TipProperty, "Select.Instance.OpenFolder");
        btnOpenFolder.Click +=
            (_, _) => PageSelectRightViewModel.OpenVersionFolder(CurrentInstance());

        var btnDelete = new MyIconButton
        {
            LogoScale = 1.1d,
            SvgIcon = "lucide/trash-2"
        };
        btnDelete.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Delete");
        btnDelete.Click += (_, _) => _ = ViewModel.DeleteVersionAsync(
            CurrentInstance(),
            btnDelete.LastClickKeyModifiers.HasFlag(KeyModifiers.Shift));

        var btnSettings = new MyIconButton
        {
            LogoScale = 1.1d
        };
        btnSettings.Click += (_, _) =>
        {
            var version = CurrentInstance();
            if (version.state == McInstanceState.Error)
                PageSelectRightViewModel.OpenVersionFolder(version);
            else
                PageSelectRightViewModel.OpenInstanceSettings(version);
        };

        UpdateInstanceButtons(CurrentInstance(), btnStar, btnSettings);
        return [btnStar, btnOpenFolder, btnDelete, btnSettings];
    }

    private void UpdateInstanceButtons(
        McInstance instance,
        MyIconButton btnStar,
        MyIconButton btnSettings)
    {
        var isFavorite = ViewModel.IsFavorite(instance);
        var starIcon = isFavorite ? "lucide/heart-filled" : "lucide/heart";
        if (btnStar.SvgIcon != starIcon)
        {
            btnStar.SvgIcon = starIcon;
            var key = isFavorite ? "Select.Instance.Unfavorite" : "Select.Instance.Favorite";
            btnStar.SetLocalizedValue(ToolTip.TipProperty, key);
            btnStar.SetLocalizedValue(AutomationProperties.NameProperty, key);
        }

        var isError = instance.state == McInstanceState.Error;
        var settingsIcon = isError ? "lucide/folder-open" : "lucide/settings";
        if (btnSettings.SvgIcon != settingsIcon)
        {
            btnSettings.SvgIcon = settingsIcon;
            var key = isError ? "Common.Action.OpenFolder" : "Select.Instance.Settings";
            btnSettings.SetLocalizedValue(ToolTip.TipProperty, key);
            btnSettings.SetLocalizedValue(AutomationProperties.NameProperty, key);
        }
    }

    public static void OpenVersionFolder(McInstance version)
    {
        PageSelectRightViewModel.OpenVersionFolder(version);
    }

    public static void OpenInstanceSettings(McInstance version)
    {
        PageSelectRightViewModel.OpenInstanceSettings(version);
    }

    #endregion
}