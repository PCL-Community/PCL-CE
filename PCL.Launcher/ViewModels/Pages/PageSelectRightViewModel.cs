using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Configuration.Storage;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.Utils.Validate;
using PCL.Core.ViewModel;
using PCL.InstanceCategories;
using PCL.Navigation;
using PCL.Views.Shell;

namespace PCL;

/// <summary>实例选择页右栏的视图模型。</summary>
public partial class PageSelectRightViewModel : ViewModelBase
{
    private readonly IInstanceCategoryService _categories;
    private readonly IInstanceGrouper _grouper;
    private readonly IInstanceListPreferenceStore _preferences;

    private string _emptySearchText = string.Empty;
    private EmptyStateKind _emptyState;
    private bool _isSortDescending;
    private InstanceSortOption _selectedSort;
    private bool _showEmptyCategories;

    public PageSelectRightViewModel(
        IInstanceCategoryService categories,
        IInstanceGrouper grouper,
        IEnumerable<IInstanceSortStrategy> sortStrategies,
        IInstanceListPreferenceStore preferences)
    {
        _categories = categories;
        _grouper = grouper;
        _preferences = preferences;
        SortOptions = [.. sortStrategies.Select(strategy => new InstanceSortOption(strategy))];

        var preference = preferences.Load();
        _selectedSort = SortOptions.FirstOrDefault(option => option.Strategy.Id == preference.SortStrategyId)
            ?? SortOptions[0];
        _isSortDescending = preference.SortDescending;
        _showEmptyCategories = preference.ShowEmptyCategories;

        categories.Changed += RefreshGroups;
    }

    public string EmptyContent =>
        _emptyState switch
        {
            EmptyStateKind.NoInstances when ShowHidden => Lang.Text(
                "Select.Instance.Hidden.EmptyMessage"),
            EmptyStateKind.NoInstances => Lang.Text("Select.Instance.Empty.Message"),
            EmptyStateKind.AllHidden => Lang.Text("Select.Instance.AllHidden.Message"),
            _ => string.Empty
        };

    public string EmptySearchContent =>
        _emptyState switch
        {
            EmptyStateKind.HiddenSearch => string.IsNullOrWhiteSpace(_emptySearchText)
                ? Lang.Text("Select.Instance.Search.EmptyInput")
                : Lang.Text("Select.Instance.Search.NoHiddenResult", _emptySearchText),
            EmptyStateKind.Search => string.IsNullOrWhiteSpace(_emptySearchText)
                ? Lang.Text("Select.Instance.Search.EmptyInput")
                : Lang.Text("Select.Instance.Search.NoResult", _emptySearchText),
            _ => string.Empty
        };

    public string EmptySearchTitle =>
        _emptyState switch
        {
            EmptyStateKind.HiddenSearch => Lang.Text("Select.Instance.Hidden.EmptySearchTitle"),
            EmptyStateKind.Search => Lang.Text("Select.Instance.EmptySearch.Title"),
            _ => string.Empty
        };

    public string EmptyTitle =>
        _emptyState switch
        {
            EmptyStateKind.NoInstances when ShowHidden =>
                Lang.Text("Select.Instance.Hidden.EmptyTitle"),
            EmptyStateKind.NoInstances => Lang.Text("Select.Instance.Empty.Title"),
            EmptyStateKind.AllHidden => Lang.Text("Select.Instance.AllHidden.Title"),
            _ => string.Empty
        };

    [ObservableProperty] public partial IReadOnlyList<InstanceGroup> Groups { get; set; } = [];

    public IReadOnlyList<InstanceSortOption> SortOptions { get; }

    public InstanceSortOption SelectedSort
    {
        get => _selectedSort;
        set
        {
            // 下拉框重建时会写入 null。
            if (value is not null && SetProperty(ref _selectedSort, value))
                ApplyPreferences();
        }
    }

    public bool IsSortDescending
    {
        get => _isSortDescending;
        private set
        {
            if (SetProperty(ref _isSortDescending, value))
                ApplyPreferences();
        }
    }

    /// <summary>搜索时始终隐藏空分类。</summary>
    public bool ShowEmptyCategories
    {
        get => _showEmptyCategories;
        private set
        {
            if (SetProperty(ref _showEmptyCategories, value))
                ApplyPreferences();
        }
    }

    public IReadOnlyList<InstanceCategory> Categories => _categories.Categories;

    [ObservableProperty] public partial bool IsBackVisible { get; set; } = true;

    [ObservableProperty] public partial bool IsDownloadVisible { get; set; } = true;

    [ObservableProperty] public partial bool IsEmptySearchVisible { get; set; }

    [ObservableProperty] public partial bool IsEmptyVisible { get; set; }

    [ObservableProperty] public partial bool IsLoading { get; set; }

    [ObservableProperty] public partial bool IsSearchBoxVisible { get; set; } = true;

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty] public partial MinecraftInstance? SelectedInstance { get; set; }

    [ObservableProperty] public partial bool ShowHidden { get; set; }

    /// <summary>重新分组并计算空态。</summary>
    public void RefreshGroups()
    {
        IsLoading = InstanceList.mcInstanceListLoader.State == LoadState.Loading;
        SelectedInstance = InstanceList.McMinecraftInstanceSelected;
        var searchText = SearchText.Trim().ToLowerInvariant();
        var isSearching = searchText.Length > 0;
        var groups = _grouper
            .Group(InstanceList.Instances, ShowHidden)
            .Select(group => isSearching
                ? group with { Instances = [.. group.Instances.Where(i => MatchesSearch(i, searchText))] }
                : group)
            .Where(group => group.Instances.Count > 0
                || (ShowEmptyCategories && !isSearching && group.Kind == InstanceGroupKind.Custom))
            .ToList();
        var hasResults = groups.Any(group => group.Instances.Count > 0);

        Groups = hasResults ? SelectedSort.Strategy.Sort(groups, IsSortDescending) : [];
        RefreshEmptyState(hasResults, searchText);
    }

    partial void OnShowHiddenChanged(bool value) => RefreshGroups();

    public static void RefreshInstances(bool force)
    {
        var folder = GameFolders.mcFolderSelected;
        if (string.IsNullOrWhiteSpace(folder))
            return;

        var root = folder.EndsWith(Path.DirectorySeparatorChar)
            ? folder
            : folder + Path.DirectorySeparatorChar;

        if (force)
        {
            Ini.Write(Path.Combine(root, "PCL.ini"), "InstanceCache", "");
            InstanceList.mcInstanceListForceRefresh = true;
        }

        Loading.LoaderFolderRun(
            InstanceList.mcInstanceListLoader,
            root,
            force
                ? Loading.LoaderFolderRunType.ForceRun
                : Loading.LoaderFolderRunType.RunOnUpdated,
            1,
            $"versions{Path.DirectorySeparatorChar}");
    }

    /// <summary>收藏夹不显示数量。</summary>
    public static string FormatGroupTitle(InstanceGroup group) =>
        group.Kind == InstanceGroupKind.Favorites
            ? group.Title
            : $"{group.Title} ({Lang.Number(group.Instances.Count, "N0")})";

    public static bool MatchesSearch(MinecraftInstance instance, string searchText)
    {
        if (string.IsNullOrEmpty(searchText)) return true;
        var presentation = InstancePresentationService.Describe(instance);
        return (instance.Name ?? "").Contains(
                   searchText,
                   StringComparison.InvariantCultureIgnoreCase)
               || presentation.Description.Contains(
                   searchText,
                   StringComparison.InvariantCultureIgnoreCase)
               || InstancePresentationService.DefaultDescription(instance)
                   .Replace(",", "")
                   .ToLowerInvariant()
                   .Trim()
                   .Contains(searchText);
    }

    [RelayCommand]
    public static void DownloadPage()
    {
        PageRouter.Navigate(PageIds.Download, SubPageIds.DownloadInstall);
    }

    [RelayCommand]
    public void SelectInstance(MinecraftInstance instance)
    {
        if (MinecraftInstanceService.FromName(instance.Directory).Check())
        {
            SelectedInstance = instance;
            InstanceList.McMinecraftInstanceSelected = instance;
            States.Game.SelectedInstance = instance.Name;
            PageRouter.Back();
            return;
        }

        OpenVersionFolder(instance);
    }

    #region 分类

    public bool IsFavorite(MinecraftInstance instance) => _categories.IsFavorite(instance);

    [RelayCommand]
    private void ToggleSortDirection() => IsSortDescending = !IsSortDescending;

    [RelayCommand]
    private void ToggleShowEmptyCategories() => ShowEmptyCategories = !ShowEmptyCategories;

    [RelayCommand]
    private async Task CreateCategoryAsync()
    {
        var name = await Dialog.AskCategoryNameAsync(
            Lang.Text("Select.Instance.Category.New"),
            Categories);
        if (name is not null && Execute(new CreateCategoryCommand(name)) && !ShowEmptyCategories)
            HintService.Show(Hints.Success(Lang.Text("Select.Instance.Category.Created", name)));
    }

    public async Task RenameCategoryAsync(InstanceCategory category)
    {
        var name = await Dialog.AskCategoryNameAsync(
            Lang.Text("Select.Instance.Category.Rename"),
            Categories,
            category.Name);
        if (name is not null)
            Execute(new RenameCategoryCommand(category.Id, name));
    }

    public async Task DeleteCategoryAsync(InstanceCategory category)
    {
        if (await Dialog.ConfirmDeleteCategoryAsync(category, CountInstances(category)))
            Execute(new DeleteCategoryCommand(category.Id));
    }

    private string GetPlacement(MinecraftInstance instance) => _categories.GetPlacement(instance);

    private int CountInstances(InstanceCategory category) =>
        InstanceList.Instances.Count(instance => GetPlacement(instance) == category.Id);

    public void ToggleFavorite(MinecraftInstance instance) =>
        Execute(new SetFavoriteCommand(instance.Directory, !IsFavorite(instance)));

    private bool Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands)
    {
        try
        {
            _categories.Execute(commands);
            return true;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Instance.Category.Error.Operation"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Select.Instance.Category.Error.Operation"));
            return false;
        }
    }

    private void ApplyPreferences()
    {
        _preferences.Save(new InstanceListPreference(SelectedSort.Strategy.Id, IsSortDescending, ShowEmptyCategories));
        RefreshGroups();
    }

    #endregion

    public static void OpenVersionFolder(MinecraftInstance version)
    {
        Basics.OpenPath(version.Directory);
    }

    public static void OpenInstanceSettings(MinecraftInstance version)
    {
        PageRouter.Navigate(
            new PageRoute(PageIds.InstanceSetup, SubPageIds.VersionOverall, version));
    }

    public async Task DeleteVersionAsync(MinecraftInstance instance, bool permanent)
    {
        try
        {
            var isHintIndie = instance.State != MinecraftInstanceState.Error
                && (instance.WorkingDirectory ?? "") != (GameFolders.mcFolderSelected ?? "");
            var canRecycle = !permanent
                && ApplicationRuntime.Current.Platform.RecycleBin.IsSupported(
                    instance.Directory);
            var confirmMsg = !permanent && !canRecycle
                ? Lang.Text("Select.Instance.Delete.RecycleBinUnavailable", instance.Name)
                : Lang.Text(
                    permanent
                        ? "Select.Instance.Delete.ConfirmPermanentMessage"
                        : "Select.Instance.Delete.ConfirmMessage",
                    instance.Name);
            var confirmFullMsg = confirmMsg
                + (isHintIndie
                    ? "\n" + Lang.Text("Select.Instance.Delete.IsolatedWarning")
                    : "");
            var dialog = await Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Select.Instance.Delete.ConfirmTitle"),
                    Content = confirmFullMsg,
                    Buttons = DialogButtons.OkCancel,
                    IsWarn = true
                });
            if (dialog.Button != 1)
                return;

            try
            {
                if (ConfigService.GetProvider(ConfigSource.GameInstance) is
                    DynamicCacheConfigStorage storage)
                    storage.InvalidateCache(instance.Directory);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, "清除实例配置缓存失败");
            }

            LaunchLogCache(instance);
            LauncherCommon.RunInNewThread(
                () =>
                {
                    try
                    {
                        if (!permanent && TryRecycleInstance(instance)) return;
                        Directories.DeleteDirectory(instance.Directory);
                        HintService.Show(
                            Hints.Success(
                                Lang.Text(
                                    "Select.Instance.Delete.PermanentSuccess",
                                    instance.Name)));
                    }
                    catch (Exception ex)
                    {
                        LauncherCommon.Log(
                            ex,
                            Lang.Text("Select.Instance.Error.Delete", instance.Name),
                            LauncherLogLevel.Feedback,
                            userSummary: Lang.Text("Select.Instance.Error.Delete", instance.Name));
                    }
                    finally
                    {
                        RefreshInstances(true);
                    }
                },
                "Instance Delete " + LauncherCommon.GetUuid(),
                ThreadPriority.BelowNormal);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Instance.Error.Delete", instance.Name),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Select.Instance.Error.Delete", instance.Name));
        }
    }

    /// <summary>重命名实例；完整复用实例设置页的文件、JSON 与快捷方式处理规则。</summary>
    [RelayCommand]
    public async Task RenameInstanceAsync(MinecraftInstance instance)
    {
        var oldName = instance.Name;
        var versionsFolder = Path.Combine(
            GameFolders.mcFolderSelected ?? string.Empty,
            "versions");
        try
        {
            var dialog = await Dialog.ShowAsync(
                new InputDialogRequest
                {
                    Title = Lang.Text("Instance.Overall.Name.EditTitle"),
                    DefaultValue = oldName,
                    ValidateRules = [new FolderNameValidator(versionsFolder, ignoreCase: false)],
                    Buttons = DialogButtons.OkCancel,
                    HighLight = false
                });
            if (!dialog.IsConfirmed)
                return;
            var newName = dialog.InputText?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(newName) || newName == oldName)
                return;

            InstanceRenameService.Rename(
                instance,
                newName,
                GameFolders.mcFolderSelected ?? string.Empty);

            HintService.Show(Hints.Success(Lang.Text("Instance.Overall.Name.RenameSuccess")));
            RefreshInstances(true);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Overall.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Error.OperationFailed"));
        }
    }

    private void RefreshEmptyState(bool hasResults, string searchText)
    {
        var hasInstances = InstanceList.Instances.Count > 0;
        var hasHidden = !hasResults
            && InstanceList.Instances.Any(instance => GetPlacement(instance) == InstancePlacement.Hidden);
        var state = (hasResults, hasInstances, ShowHidden) switch
        {
            (true, _, _) => EmptyStateKind.None,
            (_, false, _) => EmptyStateKind.NoInstances,
            (_, _, true) => hasHidden ? EmptyStateKind.HiddenSearch : EmptyStateKind.NoInstances,
            _ when searchText.Length == 0 && hasHidden => EmptyStateKind.AllHidden,
            _ => EmptyStateKind.Search
        };

        var showsList = state is EmptyStateKind.None or EmptyStateKind.Search or EmptyStateKind.HiddenSearch;
        IsBackVisible = showsList;
        IsSearchBoxVisible = showsList;
        IsEmptyVisible = !showsList;
        IsEmptySearchVisible = state is EmptyStateKind.Search or EmptyStateKind.HiddenSearch;
        IsDownloadVisible = state == EmptyStateKind.NoInstances
            && !ShowHidden
            && (HiddenFeatureState.ForceShow || !Config.Preference.Hide.PageDownload);
        SetEmptyState(state, searchText);
    }

    private void SetEmptyState(EmptyStateKind state, string searchText)
    {
        _emptyState = state;
        _emptySearchText = searchText;
        OnPropertyChanged(nameof(EmptyContent));
        OnPropertyChanged(nameof(EmptySearchContent));
        OnPropertyChanged(nameof(EmptySearchTitle));
        OnPropertyChanged(nameof(EmptyTitle));
    }

    private static bool TryRecycleInstance(MinecraftInstance instance)
    {
        var outcome = ApplicationRuntime.Current.Platform.RecycleBin.Move(
            instance.Directory,
            out var error);
        switch (outcome)
        {
            case RecycleBinOutcome.Moved:
                HintService.Show(
                    Hints.Success(
                        Lang.Text("Select.Instance.Delete.RecycleBinSuccess", instance.Name)));
                return true;

            case RecycleBinOutcome.Failed:
                throw new IOException(
                    error ?? Lang.Text("Select.Instance.Error.Delete", instance.Name));

            case RecycleBinOutcome.Unsupported:
            default:
                return false;
        }
    }

    private static void LaunchLogCache(MinecraftInstance instance)
    {
        LauncherCommon.Log($"[Minecraft] 删除实例 {instance.Name}");
    }

    private enum EmptyStateKind
    {
        None,
        NoInstances,
        AllHidden,
        HiddenSearch,
        Search
    }
}
