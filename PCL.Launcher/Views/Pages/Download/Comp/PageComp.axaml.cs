using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>
/// 资源工程搜索页：筛选 + 搜索结果列表 + 分页，点击条目进入资源详情页。
/// 供下载页的各资源子页（Mod/整合包/资源包/光影/数据包/世界）作为内容宿主复用，宿主通过 <see cref="PageIds" /> 指定资源种类，并通过
/// <see cref="SetCategoryTags" /> 注入分类筛选项。
/// </summary>
public partial class PageComp : UserControl
{
    public const int PageSize = PageCompViewModel.PageSize;

    private static readonly object[] Sources =
    [
        new CompCategoryFilterOption("Common.Option.All", "3"),
        "CurseForge",
        "Modrinth"
    ];

    private static readonly CompCategoryFilterOption[] SortOptions =
    [
        new("Common.Option.Default", "1"),
        new("Download.Comp.Sort.Relevance", "2"),
        new("Download.Comp.Sort.Downloads", "3"),
        new("Download.Comp.Sort.Follows", "4"),
        new("Download.Comp.Sort.Latest", "5"),
        new("Download.Comp.Sort.Updated", "6")
    ];

    private static readonly CompCategoryFilterOption[] ModLoaders =
    [
        new("Download.Comp.Filter.Loader.Any", "0"),
        new("Common.Installation.Forge", "1"),
        new("Common.Installation.NeoForge", "6"),
        new("Common.Installation.Fabric", "4"),
        new("Common.Installation.Quilt", "5")
    ];

    private static readonly FuncDataTemplate<object> FilterTemplate =
        new((item, _) =>
        {
            var label = new TextBlock();
            if (item is CompCategoryFilterOption option)
                label.SetLocalizedValue(TextBlock.TextProperty, option.TextKey);
            else
                label.Text = item as string;
            return label;
        });

    public PageComp() : this(Comp.CompType.Mod)
    {
        Load.State = ViewModel.Loader!;
    }

    internal PageComp(Comp.CompType type)
    {
        ViewModel = new PageCompViewModel
        {
            PageIds = type
        };
        InitializeComponent();

        PanSearchBox.Search += (_, _) => StartNewSearch();
        PanSearchBox.TextBox.KeyDown += OnSearchBoxKeyDown;
        BtnSearchReset.Click += (_, _) => ResetFilter();
        BtnSearchInstallModPack.Click += (_, _) => ViewModel.InstallModPackCommand.Execute(null);
        BtnPageFirst.Click += (_, _) =>
        {
            SyncFiltersToViewModel();
            ViewModel.FirstPageCommand.Execute(null);
        };
        BtnPageLeft.Click += (_, _) =>
        {
            SyncFiltersToViewModel();
            ViewModel.PreviousPageCommand.Execute(null);
        };
        BtnPageRight.Click += (_, _) =>
        {
            SyncFiltersToViewModel();
            ViewModel.NextPageCommand.Execute(null);
        };
        ViewModel.ProjectsChanged += RenderResults;
        ComboSearchSource.ItemsPanel = MyComboBox.InlineItemsPanel;
        ComboSearchLoader.ItemsPanel = MyComboBox.InlineItemsPanel;
        ComboSearchSort.ItemsPanel = MyComboBox.InlineItemsPanel;
        ComboSearchSource.ItemTemplate = FilterTemplate;
        TextSearchVersion.ItemTemplate = FilterTemplate;
        ComboSearchTag.ItemTemplate = FilterTemplate;
        ComboSearchTag.ContainerPrepared += PrepareFilterItem;
        ComboSearchLoader.ItemTemplate = FilterTemplate;
        ComboSearchLoader.ContainerPrepared += PrepareFilterItem;
        ComboSearchSort.ItemTemplate = FilterTemplate;
        ComboSearchSort.ItemsSource = SortOptions;
        ViewModel.CategoryOptionsChanged += ApplyCategoryTags;
        ViewModel.ScrollToTopRequested += () => PanBack.ScrollToHome();
        ViewModel.Initialize();
        DataContext = ViewModel;

        BuildVersionCombo();
        Grid.SetIsSharedSizeScope(PanProjects, true);
        ComboSearchSort.SelectedIndex = 0;
    }

    private static void PrepareFilterItem(object? sender, ContainerPreparedEventArgs args)
    {
        if (args.Container is not MyComboBoxItem item
            || item.Content is not CompCategoryFilterOption option) return;
        item.IsEnabled = option.IsEnabled;
        item.Margin = option.IsIndented ? new Thickness(15d, 0d, 0d, 0d) : default;
        if (option.ToolTipKey is not null)
            item.SetLocalizedValue(ToolTip.TipProperty, option.ToolTipKey);
        else
            item.ClearValue(ToolTip.TipProperty);
    }

    public PageCompViewModel ViewModel { get; }

    public Comp.CompType PageIds
    {
        get => ViewModel.PageIds;
        set
        {
            if (ViewModel.PageIds == value) return;
            ViewModel.PageIds = value;
            if (IsPageInitialized) ApplyPageIdsUi();
        }
    }

    public string? TargetGameVersion => ViewModel.TargetGameVersion;

    public Comp.CompLoaderType TargetModLoader => ViewModel.TargetModLoader;

    public bool SupportCurseForge
    {
        get => ViewModel.SupportCurseForge;
        set
        {
            if (ViewModel.SupportCurseForge == value) return;
            ViewModel.SupportCurseForge = value;
            if (IsPageInitialized) ApplySourceVisibility();
        }
    }

    public bool SupportModrinth
    {
        get => ViewModel.SupportModrinth;
        set
        {
            if (ViewModel.SupportModrinth == value) return;
            ViewModel.SupportModrinth = value;
            if (IsPageInitialized) ApplySourceVisibility();
        }
    }

    public MyScrollViewer ScrollViewer => PanBack;

    internal MyLoading LoadingIndicator => Load;

    internal MyCard LoadingCard => PanLoad;

    internal StackPanel ContentPanel => PanContent;

    internal StackPanel AlwaysPanel => PanAlways;

    internal Loading.LoaderBase PageLoader => ViewModel.Loader!;

    internal bool IsPageInitialized { get; private set; }

    public string? SelectedGameVersion => ViewModel.SelectedGameVersion;

    public Comp.CompLoaderType SelectedModLoader => ViewModel.SelectedModLoader;

    public event Action<CompDetailParameter>? CompDetailRequested;

    public void SetCategoryTags(IEnumerable<CompCategoryTag> tags)
    {
        ViewModel.SetCategoryTags(
            tags.Select(tag => new CompCategoryFilterTag(
                tag.TextKey,
                tag.Tag,
                tag.IsIndented,
                tag.ToolTipKey)));
    }

    public void ApplySearchContext(string? gameVersion, Comp.CompLoaderType modLoader)
    {
        ViewModel.ApplySearchContext(gameVersion, modLoader);
        if (!IsPageInitialized) return;
        TextSearchVersion.Text = ViewModel.SearchVersionText;
        TextSearchVersion.SelectedIndex = string.IsNullOrEmpty(ViewModel.SearchVersionText)
            ? -1
            : TextSearchVersion.SelectedIndex;
        if (ViewModel.IsLoaderComboVisible)
            ComboSearchLoader.SelectedIndex = ViewModel.SearchLoaderIndex;
        ApplySourceVisibility();
        StartNewSearch();
    }

    public void RefreshSearch()
    {
        StartNewSearch();
    }

    internal Comp.CompProjectRequest BuildLoaderInput()
    {
        SyncFiltersToViewModel();
        return ViewModel.BuildRequest();
    }

    public void RefreshFavoriteStatuses()
    {
        ViewModel.RefreshAllFavoriteStatus();
        foreach (var child in PanProjects.Children)
            if (child is MyCompItem item)
                item.ApplyFavoriteIcon();
    }

    internal void InitializeForLoad(CompSearchContext? context = null)
    {
        if (context is not null)
            ApplySearchContext(context.TargetGameVersion, context.TargetModLoader);

        if (IsPageInitialized) return;
        IsPageInitialized = true;

        ApplyPageIdsUi();

        if (!string.IsNullOrEmpty(ViewModel.TargetGameVersion))
            TextSearchVersion.Text = ViewModel.TargetGameVersion;

        StartNewSearch();
    }

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        StartNewSearch();
        e.Handled = true;
    }

    private void ApplyPageIdsUi()
    {
        LabLoader.IsVisible = ViewModel.IsLoaderLabelVisible;
        ComboSearchLoader.IsVisible = ViewModel.IsLoaderLabelVisible;
        var options = ViewModel.IsShaderLoaderComboVisible
            ? PageCompViewModel.ShaderLoaders
            : ModLoaders;
        if (ComboSearchLoader.IsVisible && !ReferenceEquals(ComboSearchLoader.ItemsSource, options))
        {
            StoreLoaderSelection();
            ComboSearchLoader.ItemsSource = options;
            ComboSearchLoader.SelectedIndex = ViewModel.IsShaderLoaderComboVisible
                ? ViewModel.SearchShaderLoaderIndex
                : ViewModel.SearchLoaderIndex;
        }
        BtnSearchInstallModPack.IsVisible = ViewModel.IsInstallModPackVisible;
        ApplySourceVisibility();
    }

    private void ApplySourceVisibility()
    {
        var selected = ComboSearchSource.SelectedItem;
        var sources = (ViewModel.SupportCurseForge, ViewModel.SupportModrinth) switch
        {
            (true, true) => Sources,
            (true, false) => [Sources[0], Sources[1]],
            (false, true) => [Sources[0], Sources[2]],
            _ => [Sources[0]]
        };
        ComboSearchSource.ItemsSource = sources;
        var index = selected is null ? 0 : Array.IndexOf(sources, selected);
        ComboSearchSource.SelectedIndex = index >= 0 ? index : sources.Length - 1;
    }

    private void RenderResults()
    {
        try
        {
            foreach (var child in PanProjects.Children)
                if (child is MyCompItem row)
                    row.UnloadLogo();
            PanProjects.Children.Clear();
            var rows = new Control[ViewModel.Projects.Count];
            for (var i = 0; i < rows.Length; i++)
            {
                var project = ViewModel.Projects[i];
                rows[i] = new MyVirtualizingElement<MyCompItem>(() =>
                {
                    var compItem = new MyCompItem(project);
                    compItem.Click += OnCompItemClick;
                    return compItem;
                })
                {
                    Height = MyCompItem.RowHeight
                };
            }

            if (rows.Length > 0)
                PanProjects.Children.AddRange(rows);
            else
            {
                var empty = new TextBlock
                {
                    Margin = new Thickness(0, 6, 0, 6)
                };
                empty.SetLocalizedValue(
                    TextBlock.TextProperty,
                    "Download.Comp.List.NoResults");
                PanProjects.Children.Add(empty);
            }

            HintError.IsVisible = ViewModel.IsErrorVisible;
            HintError.Text = ViewModel.ErrorMessage;
            CardPages.IsVisible = ViewModel.IsPagerVisible || ViewModel.CurrentPage > 0;
            BtnPageFirst.IsEnabled = ViewModel.CanGoFirst;
            BtnPageLeft.IsEnabled = ViewModel.CanGoLeft;
            BtnPageRight.IsEnabled = ViewModel.CanGoRight;
            BtnPageFirst.Opacity = ViewModel.FirstOpacity;
            BtnPageLeft.Opacity = ViewModel.LeftOpacity;
            BtnPageRight.Opacity = ViewModel.RightOpacity;
            LabPage.Text = ViewModel.PageText;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "可视化资源列表失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Download.Comp.Error.OperationFailed"));
        }
    }

    private void OnCompItemClick(MyCompItem item)
    {
        SyncFiltersToViewModel();
        var context = new CompDetailParameter(
            item.Project,
            PageIds,
            ViewModel.SelectedGameVersion,
            ViewModel.SelectedModLoader);
        var handler = CompDetailRequested;
        if (handler is not null)
        {
            handler(context);
            return;
        }

        PageRouter.Navigate(
            Navigation.PageIds.CompDetail,
            null,
            context);
    }

    private void StartNewSearch()
    {
        SyncFiltersToViewModel();
        ViewModel.StartNewSearch();
    }

    private void SyncFiltersToViewModel()
    {
        ViewModel.SearchText = PanSearchBox.Text;
        ViewModel.SearchVersionText = TextSearchVersion.Text ?? string.Empty;
        ViewModel.SearchSourceIndex = Array.IndexOf(Sources, ComboSearchSource.SelectedItem);
        ViewModel.SearchTagIndex = ComboSearchTag.SelectedIndex;
        ViewModel.SearchSortIndex = ComboSearchSort.SelectedIndex;
        StoreLoaderSelection();
    }

    private void StoreLoaderSelection()
    {
        if (ReferenceEquals(ComboSearchLoader.ItemsSource, ModLoaders))
            ViewModel.SearchLoaderIndex = ComboSearchLoader.SelectedIndex;
        else if (ReferenceEquals(ComboSearchLoader.ItemsSource, PageCompViewModel.ShaderLoaders))
            ViewModel.SearchShaderLoaderIndex = ComboSearchLoader.SelectedIndex;
    }

    private void BuildVersionCombo()
    {
        var anyItem = new CompCategoryFilterOption("Download.Comp.Filter.Version.Any", "");
        var highest = ViewModel.GetHighestReleaseVersion();
        var common = PageCompViewModel.CommonGameVersions;
        object[] versions = string.IsNullOrEmpty(highest) || highest == common[0]
            ? [anyItem, .. common]
            : [anyItem, highest, .. common];
        TextSearchVersion.ItemsSource = versions;
        TextSearchVersion.SelectedIndex = -1;
        TextSearchVersion.Text = string.Empty;
    }

    private void ApplyCategoryTags()
    {
        var selectedIndex = ComboSearchTag.SelectedIndex;
        ComboSearchTag.ItemsSource = ViewModel.CategoryOptions.ToArray();
        ComboSearchTag.SelectedIndex =
            selectedIndex >= 0 && selectedIndex < ComboSearchTag.ItemCount
                ? selectedIndex
                : 0;
    }

    private void ResetFilter()
    {
        PanSearchBox.Text = "";
        TextSearchVersion.SelectedIndex = -1;
        TextSearchVersion.Text = "";
        ComboSearchSource.SelectedIndex = 0;
        ComboSearchTag.SelectedIndex = 0;
        ViewModel.SearchLoaderIndex = 0;
        ViewModel.SearchShaderLoaderIndex = 0;
        ComboSearchLoader.SelectedIndex = 0;
        ComboSearchSort.SelectedIndex = 0;
        StartNewSearch();
    }
}

/// <summary>打开资源详情页时携带的筛选上下文。</summary>
/// <param name="Project">资源工程。</param>
/// <param name="TargetType">目标资源种类。</param>
/// <param name="TargetGameVersion">目标 Minecraft 版本；为空表示不限制。</param>
/// <param name="TargetModLoader">目标模组加载器。</param>
public sealed record CompDetailParameter(
    Comp.CompProject Project,
    Comp.CompType TargetType,
    string? TargetGameVersion,
    Comp.CompLoaderType TargetModLoader);