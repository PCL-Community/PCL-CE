using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using PCL.Core.App.Localization;
using PCL.InstanceCategories;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.Views.Shell;

namespace PCL.Views.Pages.Select;

/// <summary>实例选择页右栏：把视图模型的分组渲染为卡片。</summary>
public partial class PageSelectRight : MyPageRight, IRefreshable, IShellShortcutTarget
{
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
    [Obsolete("仅供 XAML 编译器使用，请通过依赖注入创建页面。", error: true)]
    public PageSelectRight() => throw new NotSupportedException();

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
            ToolTip.TipProperty, "Select.Instance.Sort.AscendingOrDescending");

        BtnShowEmptyCategories.SvgIcon = ViewModel.ShowEmptyCategories ? "lucide/eye" : "lucide/eye-off";
        BtnShowEmptyCategories.SetLocalizedValue(
            ToolTip.TipProperty, "Select.Instance.Category.EmptyShownOrHidden");
    }

    private void RenderGroups()
    {
        try
        {
            PanMain.Children.Clear();
            foreach (var group in ViewModel.Groups)
                PanMain.Children.Add(CreateGroupCard(group));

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

    private MyCard CreateGroupCard(InstanceGroup group)
    {
        var card = new MyCard
        {
            Margin = new Thickness(0d, 0d, 0d, 15d)
        };
        LocalizedText.TryBind(card, "Title", () => PageSelectRightViewModel.FormatGroupTitle(group));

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
                case > 32:
                    panel.Children.Add(VirtualizedRows.Create(group.Instances, CreateInstanceItem));
                    break;
                default:
                    foreach (var instance in group.Instances)
                        panel.Children.Add(CreateInstanceItem(instance));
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
            CreateMenuItem("Select.Instance.Category.Rename", "lucide/pencil",
                () => _ = ViewModel.RenameCategoryAsync(category)),
            CreateMenuItem("Select.Instance.Category.Delete", "lucide/trash-2",
                () => _ = ViewModel.DeleteCategoryAsync(category)));
        return button;
    }

    private static void OpenMenu(Control anchor, params Control[] items) =>
        new ContextMenu { ItemsSource = items }.Open(anchor);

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

    private MyListItem CreateInstanceItem(MinecraftInstance instance)
    {
        var presentation = InstancePresentationService.Describe(instance);
        var info = instance.Info;

        var newItem = new MyListItem
        {
            Title = instance.Name,
            Height = 42d,
            Tag = instance,
            Type = MyListItem.CheckType.Clickable,
            PlainTags =
            [
                InstancePresentationService.GetVanillaNameDisplay(info.VanillaName),
                .. info switch
                {
                    { HasForge: true }
                        => [$"Forge{MinecraftInstanceInfo.FormatVersion(info.Forge)}"],
                    { HasNeoForge: true }
                        => [$"NeoForge{MinecraftInstanceInfo.FormatVersion(info.NeoForge)}"],
                    { HasCleanroom: true }
                        => [$"Cleanroom{MinecraftInstanceInfo.FormatVersion(info.Cleanroom)}"],
                    { HasLabyMod: true }
                        => [$"LabyMod{MinecraftInstanceInfo.FormatVersion(info.LabyMod)}"],
                    { HasQuilt: true }
                        => [$"Quilt{MinecraftInstanceInfo.FormatVersion(info.Quilt)}"],
                    { HasFabric: true }
                        => [$"Fabric{MinecraftInstanceInfo.FormatVersion(info.Fabric)}"],
                    _ => (string[])[]
                },
                .. info.HasLiteLoader
                    ? (string[])["LiteLoader"]
                    : [],
                .. info.HasOptiFine
                    ? (string[])[$"OptiFine{MinecraftInstanceInfo.FormatVersion(info.OptiFine)}"]
                    : []
            ],
            Logo = ResolveInstanceLogo(instance, presentation.Logo)
        };

        LocalizedText.TryBind(newItem, "Info", () => presentation.Description);
        AttachInstanceActions(newItem, instance);
        return newItem;

        static string ResolveInstanceLogo(MinecraftInstance instance, string logo)
        {
            try
            {
                return logo.EndsWith(Path.Combine("PCL", "Logo.png"))
                    ? Path.Combine(instance.Directory, "PCL", "Logo.png")
                    : logo;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    Lang.Text("Select.Instance.Error.IconLoad"),
                    LauncherLogLevel.Hint,
                    userSummary: Lang.Text("Select.Instance.Error.IconLoad"));
                return $"{LauncherPaths.ImageRoot}Blocks/RedstoneBlock.png";
            }
        }
    }

    private void AttachInstanceActions(MyListItem item, MinecraftInstance version)
    {
        item.Click += (_, _) => ViewModel.SelectInstance(version);
        item.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(item).Properties.IsRightButtonPressed)
                PageSelectRightViewModel.OpenInstanceSettings(version);
        };

        var isFavorite = ViewModel.IsFavorite(version);
        var btnStar = new MyIconButton
        {
            LogoScale = 1.1d,
            SvgIcon = isFavorite ? "lucide/heart-filled" : "lucide/heart"
        };
        btnStar.SetLocalizedValue(
            ToolTip.TipProperty,
            isFavorite ? "Select.Instance.Unfavorite" : "Select.Instance.Favorite");
        btnStar.Click += (_, _) => ViewModel.ToggleFavorite(version);

        var btnOpenFolder = new MyIconButton
        {
            LogoScale = 1.1d,
            SvgIcon = "lucide/folder-open"
        };
        btnOpenFolder.SetLocalizedValue(ToolTip.TipProperty, "Select.Instance.OpenFolder");
        btnOpenFolder.Click += (_, _) => PageSelectRightViewModel.OpenVersionFolder(version);

        var btnDelete = new MyIconButton
        {
            LogoScale = 1.1d,
            SvgIcon = "lucide/trash-2"
        };
        btnDelete.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Delete");
        btnDelete.Click += (_, _) => _ = ViewModel.DeleteVersionAsync(
            version,
            btnDelete.LastClickKeyModifiers.HasFlag(KeyModifiers.Shift));

        var btnSettings = new MyIconButton
        {
            LogoScale = 1.1d,
            SvgIcon = version.State == MinecraftInstanceState.Error
                ? "lucide/folder-open"
                : "lucide/settings"
        };
        btnSettings.SetLocalizedValue(
            ToolTip.TipProperty,
            version.State == MinecraftInstanceState.Error
                ? "Common.Action.OpenFolder"
                : "Select.Instance.Settings");
        if (version.State == MinecraftInstanceState.Error)
            btnSettings.Click += (_, _) => PageSelectRightViewModel.OpenVersionFolder(version);
        else
            btnSettings.Click += (_, _) => PageSelectRightViewModel.OpenInstanceSettings(version);

        item.Buttons = [btnStar, btnOpenFolder, btnDelete, btnSettings];
    }

    public static void OpenVersionFolder(MinecraftInstance version)
    {
        PageSelectRightViewModel.OpenVersionFolder(version);
    }

    public static void OpenInstanceSettings(MinecraftInstance version)
    {
        PageSelectRightViewModel.OpenInstanceSettings(version);
    }

    #endregion
}