using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.Views.Pages.Download;
using PCL.Views.Shell;

namespace PCL.Views.Pages.Instance;

/// <summary>
/// 实例本地资源页：模组 / 资源包 / 光影 / 结构文件的列表与管理。 支持搜索、按状态筛选、排序、全选与多选批量启用/禁用/更新/删除与导出资源信息。 加载由
/// <see cref="LocalComp.CompResourceListLoader" /> 驱动，页面实现 <see cref="ICompLocalPage" />
/// 以便业务层查询加载状态和当前目录。
/// </summary>
public partial class PageInstanceCompResource
    : MyPageRight, IPageView, IRefreshable, ICompLocalPage
{
    private readonly Comp.CompType _compType;
    private readonly RadioButtonSelectionIndicator _filterSelectionIndicator;
    private readonly DispatcherTimer _searchTimer;
    private readonly ResourceSwipeSelector _swipeSelector;

    private bool _isBuilding;
    private bool _loaderInitialized;
    private bool _refreshed;

    public PageInstanceCompResource() : this(Comp.CompType.Mod)
    {
    }

    public PageInstanceCompResource(Comp.CompType compType)
    {
        _compType = compType;
        InitializeComponent();
        _filterSelectionIndicator = new RadioButtonSelectionIndicator(
            PanFilter,
            FilterSelectionIndicator,
            PanFilterSelect);
        DataContext = ViewModel;
        PanScroll = PanBack;
        SearchBox.SetLocalizedValue(MySearchBox.HintTextProperty, "Instance.Resource.Search.Hint");
        BtnFilterAll.Bind(
            MyRadioButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.FilterAllText))
            {
                Source = ViewModel
            });
        BtnFilterEnabled.Bind(
            MyRadioButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.FilterEnabledText))
            {
                Source = ViewModel
            });
        BtnFilterDisabled.Bind(
            MyRadioButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.FilterDisabledText))
            {
                Source = ViewModel
            });
        BtnFilterUpdatable.Bind(
            MyRadioButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.FilterUpdatableText))
            {
                Source = ViewModel
            });
        BtnFilterError.Bind(
            MyRadioButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.FilterErrorText))
            {
                Source = ViewModel
            });
        BtnFilterDuplicate.Bind(
            MyRadioButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.FilterDuplicateText))
            {
                Source = ViewModel
            });
        BtnSort.Bind(
            MyIconTextButton.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.SortText))
            {
                Source = ViewModel
            });
        TxtEmptyTitle.Bind(
            TextBlock.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.EmptyTitle))
            {
                Source = ViewModel
            });
        TxtEmptyDescription.Bind(
            TextBlock.TextProperty,
            new Binding(nameof(PageInstanceCompResourceViewModel.EmptyDescription))
            {
                Source = ViewModel
            });
        ViewModel.Configure(compType, CurrentLoaderFolder);
        ViewModel.ReloadRequested += () => ReloadList(true);
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ViewModel.IsChangingFiles))
                IsEnabled = !ViewModel.IsChangingFiles;
            if (string.IsNullOrEmpty(args.PropertyName))
                RefreshSelectBar();
        };
        PanList.CreateRow = CreateEntryItem;
        PanList.PrepareRow = (row, entry) =>
            row.PrepareEntry(entry, GetPathHint(entry), ViewModel.IsSelected(entry));
        _swipeSelector = new ResourceSwipeSelector(
            PanList,
            PanSelect,
            () => ViewModel.VisibleEntries.Count,
            index => index >= 0
                && index < ViewModel.VisibleEntries.Count
                && ViewModel.IsSelected(ViewModel.VisibleEntries[index]),
            SetSwipeSelected,
            RefreshSelectBar);
        _searchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300d)
        };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            BuildList();
        };
        SearchBox.TextChanged += (_, _) =>
        {
            ViewModel.SetSearch(SearchBox.Text ?? string.Empty);
            _searchTimer.Stop();
            _searchTimer.Start();
        };
        BtnManageBack.Click += (_, _) => ViewModel.GoBackToParentFolder();
        BtnManageOpen.Click += (_, _) => OpenCurrentFolder();
        BtnManageInstall.Click += (_, _) => InstallFromFiles();
        BtnManageDownload.Click += (_, _) => DownloadNew();
        BtnManageDownload.IsVisible =
            HiddenFeatureState.ForceShow || !Config.Preference.Hide.PageDownload;
        BtnManageDownload.IsVisible &= ViewModel.ShowManageDownload;
        BtnHintDownload.IsVisible = ViewModel.ShowHintDownload;
        BtnManageSelectAll.Click += (_, _) => UpdateSelection(ViewModel.ToggleSelectAll);
        BtnManageInfoExport.Click += (_, _) => _ = ExportInfoAsync();
        BtnHintBack.Click += (_, _) => ViewModel.GoBackToParentFolder();
        BtnHintInstall.Click += (_, _) => InstallFromFiles();
        BtnHintDownload.Click += (_, _) => DownloadNew();
        BtnHintOpen.Click += (_, _) => OpenCurrentFolder();
        BtnSchematicDownloadMod.Click += (_, _) => DownloadNewForSchematic();
        BtnSchematicVersionSelect.Click += (_, _) =>
        {
            PageRouter.Navigate(PageIds.Launch);
            PageRouter.Navigate(PageIds.InstanceSelect);
        };

        foreach (var button in new[]
                 {
                     BtnFilterAll,
                     BtnFilterEnabled,
                     BtnFilterDisabled,
                     BtnFilterUpdatable,
                     BtnFilterError,
                     BtnFilterDuplicate
                 })
            button.Check += (sender, _) =>
            {
                if (_isBuilding) return;
                if (sender.Tag is string tag && int.TryParse(tag, out var index))
                    ViewModel.ApplyFilter(index);
                BuildList(rebuildEntries: false);
                Dispatcher.UIThread.Post(
                    _filterSelectionIndicator.Update,
                    DispatcherPriority.Loaded);
            };
        BtnSort.Click += (_, _) => ShowSortMenu();

        PanSelect.UpdateButton.Click += (_, _) => _ = UpdateSelectedAsync();
        PanSelect.EnableButton.Click += (_, _) => _ = ViewModel.SetSelectedEnabledAsync(true);
        PanSelect.DisableButton.Click += (_, _) => _ = ViewModel.SetSelectedEnabledAsync(false);
        PanSelect.FavoritesButton.Click += (_, _) => ShowFavoritesMenu();
        PanSelect.ShareButton.Click += (_, _) => ShareSelected();
        PanSelect.DeleteButton.Click += (_, _) => DeleteSelected();
        PanSelect.CancelButton.Click += (_, _) => UpdateSelection(ViewModel.ClearSelection);

        AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (Application.Current?.PlatformSettings?.HotkeyConfiguration.SelectAll
                        .Any(gesture => gesture.Matches(e))
                    != true)
                    return;
                if (SearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(SearchBox.Text))
                    return;
                UpdateSelection(() => ViewModel.SetAllSelected(true));
                e.Handled = true;
            },
            RoutingStrategies.Tunnel);

        AttachedToVisualTree += (_, _) => FileDragHandler.FileDropped += OnFileDropped;
        DetachedFromVisualTree += (_, _) => FileDragHandler.FileDropped -= OnFileDropped;
        LoaderInit();
    }

    private string CompNameKey => ViewModel.CompNameKey;

    public PageInstanceCompResourceViewModel ViewModel { get; } = new();

    private string CurrentLoaderFolder
    {
        get
        {
            var instance = PageInstanceLeft.ResolveInstance();
            if (instance is null)
                return string.Empty;
            var root = instance.Info.HasLabyMod
                ? Path.Combine(
                    instance.PathIndie,
                    "labymod-neo",
                    "fabric",
                    instance.Info.VanillaName)
                : instance.PathIndie;
            return Path.Combine(root, LocalComp.GetPathNameByCompType(_compType))
                + Path.DirectorySeparatorChar;
        }
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        ViewModel.ResetListViewState();
        ViewModel.SetCurrentFolder(string.Empty);
        ViewModel.Configure(_compType, CurrentLoaderFolder);
        BtnManageBack.IsVisible = false;
        SearchBox.Text = string.Empty;
        if (_refreshed)
        {
            ReloadList();
            return;
        }

        _refreshed = true;
        PanBack.ScrollToHome();
        ReloadList();
        ShowSchematicHintIfNeeded();
    }

    public override void OnNavigatedFrom()
    {
        _infoRequest++;
        _searchTimer.Stop();
        UpdateSelection(ViewModel.InvalidateList);
    }

    public void Refresh()
    {
        ForceReload(_compType);
    }

    private async void ShowSchematicHintIfNeeded()
    {
        if (_compType != Comp.CompType.Schematic || States.Hint.SchematicFirstTime)
            return;
        try
        {
            await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Instance.Saves.Folder.DoubleClickHint.Title"),
                    Content = Lang.Text("Instance.Saves.Folder.DoubleClickHint.Message"),
                    Buttons = DialogButtons.GotIt
                });
            States.Hint.SchematicFirstTime = true;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "显示原理图操作提示失败", LauncherLogLevel.Developer);
        }
    }

    #region 目录与安装

    private void OpenCurrentFolder()
    {
        var path = CurrentFolderPath ?? CurrentLoaderFolder;
        if (string.IsNullOrEmpty(path))
            return;
        Directory.CreateDirectory(path);
        Basics.OpenPath(path);
    }

    #endregion

    #region 加载

    private void LoaderInit()
    {
        if (_loaderInitialized)
            return;
        _loaderInitialized = true;
        PageLoaderInit(
            Load,
            PanLoad,
            PanAllBack,
            null,
            LocalComp.CompResourceListLoader,
            _ => BuildFromLoaderOutput(),
            GetLoaderData,
            false);
    }

    private LocalComp.CompLocalLoaderData GetLoaderData()
    {
        var instance = PageInstanceLeft.ResolveInstance();
        var loaders = new List<Comp.CompLoaderType>();
        switch (_compType)
        {
            case Comp.CompType.Mod:
                loaders = LocalComp.GetCurrentVersionModLoader();
                break;

            case Comp.CompType.ResourcePack:
            case Comp.CompType.Schematic:
                loaders = [Comp.CompLoaderType.Minecraft];
                break;

            case Comp.CompType.Shader:
                loaders =
                [
                    Comp.CompLoaderType.OptiFine,
                    Comp.CompLoaderType.Iris,
                    Comp.CompLoaderType.Vanilla,
                    Comp.CompLoaderType.Canvas
                ];
                break;

            case Comp.CompType.Any:
            case Comp.CompType.ModPack:
            case Comp.CompType.DataPack:
            case Comp.CompType.Plugin:
            case Comp.CompType.World:
                break;

            default:
                throw new ArgumentOutOfRangeException();
        }

        return new LocalComp.CompLocalLoaderData
        {
            gameVersion = instance!,
            Page = this,
            CurrentFolderPath = CurrentFolderPath,
            loaders = loaders,
            compType = _compType,
            compPath = CurrentLoaderFolder
        };
    }

    public bool LoaderRun(Loading.LoaderFolderRunType type)
    {
        var loadPath = CurrentFolderPath ?? CurrentLoaderFolder;
        return Loading.LoaderFolderRun(
            LocalComp.CompResourceListLoader,
            loadPath,
            type,
            loaderInput: GetLoaderData());
    }

    private void ReloadList(bool forceReload = false)
    {
        if (!LoaderRun(
                forceReload || CompLocalUpdateRegistry.IsUpdating(ViewModel.RootFolderPath)
                    ? Loading.LoaderFolderRunType.ForceRun
                    : Loading.LoaderFolderRunType.RunOnUpdated))
            return;

        // 只有真正开始新一轮加载时才收起旧内容，避免无变化刷新把页面清空。
        ViewModel.BeginLoading();
        ViewModel.ResetListViewState();
        PanSelect.UpdateSelection(false, 0, ViewModel.SelectedText);
        SearchBox.Text = string.Empty;
        PanBack.ScrollToHome();
        LauncherCommon.Log($"[System] 已刷新 {_compType} 列表");
    }

    public static void ForceReload(Comp.CompType compType)
    {
        var subType = compType switch
        {
            Comp.CompType.ResourcePack => SubPageIds.VersionResourcePack,
            Comp.CompType.Shader => SubPageIds.VersionShader,
            Comp.CompType.Schematic => SubPageIds.VersionSchematic,
            _ => SubPageIds.VersionMod
        };
        if (PageRouter.Current.Page == PageIds.InstanceSetup
            && PageRouter.Current.SubPage == subType
            && PageRouter.CurrentPage is PageInstanceCompResource page)
        {
            Comp.compProjectCache.Clear();
            Comp.compFilesCache.Clear();
            try
            {
                File.Delete(Path.Combine(LauncherPaths.Temp, "Cache", "LocalComp.json"));
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, "强制刷新时清理本地工程信息缓存失败");
            }

            page.ViewModel.SetCurrentFolder(string.Empty);
            page.ViewModel.ClearSelection();
            page.ReloadList(true);
        }
    }

    private void BuildFromLoaderOutput()
    {
        try
        {
            var output = LocalComp.CompResourceListLoader.output;
            ViewModel.Configure(_compType, CurrentLoaderFolder);
            ViewModel.SetEntries(output ?? []);

            var instance = PageInstanceLeft.ResolveInstance();
            if (instance is null)
                return;

            if (!ViewModel.HasEntriesInCurrentFolder)
            {
                if (_compType == Comp.CompType.Schematic
                    && !Directory.Exists(Path.Combine(instance.PathIndie, "schematics")))
                    ShowSchematicEmptyPanel();
                else
                    ShowEmptyPanel();
                return;
            }

            ViewModel.ShowListPanel();
            PanListBack.Opacity = 1d;
            BuildList(rebuildEntries: false);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }
    }

    private void ShowEmptyPanel()
    {
        PanLoad.IsVisible = false;
        PanSelect.UpdateSelection(false, 0, ViewModel.SelectedText);
        ViewModel.ApplyEmptyState();
        BtnHintBack.IsVisible = ViewModel.ShowHintBack;
        BtnManageBack.IsVisible = ViewModel.ShowManageBack;
        BtnHintDownload.IsVisible = ViewModel.ShowHintDownload;
    }

    private void ShowSchematicEmptyPanel()
    {
        PanLoad.IsVisible = false;
        PanSelect.UpdateSelection(false, 0, ViewModel.SelectedText);
        ViewModel.ApplySchematicEmptyState();
    }

    private void BuildList(bool reuseUnchangedRows = false, bool rebuildEntries = true)
    {
        if (_isBuilding || PanList is null)
            return;
        _isBuilding = true;
        try
        {
            var previous = reuseUnchangedRows
                ? PanList.ItemsSource as LocalComp.LocalCompFile[]
                : null;
            if (rebuildEntries)
                ViewModel.RebuildVisibleEntries();
            if (previous is null
                || previous.Length != PanList.ItemCount
                || !previous.SequenceEqual(ViewModel.VisibleEntries))
            {
                _swipeSelector.Cancel();
                PanList.ItemsSource = ViewModel.VisibleEntries.ToArray();
            }

            PanListBack.Opacity = 1d;
            BtnManageBack.IsVisible = ViewModel.IsFolderView;
            RefreshFilterTexts();
            RefreshSelectBar();
        }
        finally
        {
            _isBuilding = false;
        }
    }

    private void RefreshFilterTexts()
    {
        BtnFilterEnabled.IsVisible = ViewModel.ShowFilterEnabled;
        BtnFilterDisabled.IsVisible = ViewModel.ShowFilterDisabled;
        BtnFilterUpdatable.IsVisible = ViewModel.ShowFilterUpdatable;
        BtnFilterError.IsVisible = ViewModel.ShowFilterError;
        BtnFilterDuplicate.IsVisible = ViewModel.ShowFilterDuplicate;
        LocalCompPageSupport.SyncFilter(PanFilter, ViewModel.FilterIndex);
    }

    private void ShowSortMenu()
    {
        LocalCompPageSupport.ShowSortMenu(
            BtnSort,
            PageInstanceCompResourceViewModel.GetSortNames(),
            index =>
            {
                ViewModel.ApplySort(index);
                BuildList(rebuildEntries: false);
            });
    }

    private string? GetPathHint(LocalComp.LocalCompFile entry)
    {
        if (string.IsNullOrEmpty(ViewModel.RootFolderPath))
            return null;
        var path = entry.IsFolder ? entry.ActualPath : entry.path;
        try
        {
            var relative = Path.GetRelativePath(ViewModel.RootFolderPath, path);
            return relative == "."
                || !relative.Contains(Path.DirectorySeparatorChar)
                    ? null
                    : relative;
        }
        catch
        {
            return null;
        }
    }

    private MyLocalModItem CreateEntryItem(LocalComp.LocalCompFile entry)
    {
        var item = new MyLocalModItem(entry);
        item.CheckedChanged += (row, value) =>
        {
            if (ViewModel.IsSelected(row.Entry) == value)
                return;
            ViewModel.SetSelected(row.Entry, value);
            RefreshSelectBar();
        };
        item.FolderEntered += row => ViewModel.EnterFolder(row.Entry);
        item.UpdateRequested += row => _ = ShowUpdateConfirmAsync(row);
        item.ChangelogRequested += static row =>
            PageInstanceCompResourceViewModel.ShowUpdateLog(row.Entry);
        item.InfoRequested += row => ShowEntryInfo(row.Entry);
        item.OpenLocationRequested += OpenLocation;
        item.DeleteRequested += row => _ = ViewModel.DeleteEntryAsync(row.Entry);
        item.EnableDisableRequested += row => ViewModel.ToggleEntry(row.Entry);

        item.SetDeferredButtons(CreateEntryButtons);
        return item;
    }

    private void OpenLocation(MyLocalModItem row)
    {
        Basics.OpenPath(
            row.Entry.IsFolder
                ? row.Entry.ActualPath
                : Path.GetDirectoryName(row.Entry.path) ?? CurrentLoaderFolder);
    }

    private List<MyIconButton> CreateEntryButtons(MyLocalModItem item)
    {
        var entry = item.Entry;
        var btnInfo = new MyIconButton
        {
            SvgIcon = "lucide/info",
            LogoScale = 1d
        };
        btnInfo.SetLocalizedValue(ToolTip.TipProperty, "Instance.Saves.Detail");
        btnInfo.Click += (_, _) => ShowEntryInfo(item.Entry);

        var btnOpen = new MyIconButton
        {
            SvgIcon = "lucide/folder-open",
            LogoScale = 1.05d
        };
        btnOpen.SetLocalizedValue(ToolTip.TipProperty, "Instance.Saves.OpenFileLocation");
        btnOpen.Click += (_, _) => OpenLocation(item);

        var buttons = new List<MyIconButton>
        {
            btnInfo,
            btnOpen
        };
        if (_compType == Comp.CompType.Mod
            && !entry.IsFolder
            && entry.State != LocalComp.LocalCompFile.LocalFileStatus.Unavailable)
        {
            var fine = entry.State == LocalComp.LocalCompFile.LocalFileStatus.Fine;
            var btnEd = new MyIconButton
            {
                SvgIcon = fine ? "lucide/circle-minus" : "lucide/circle-check",
                LogoScale = 1.0d
            };
            btnEd.SetLocalizedValue(
                ToolTip.TipProperty,
                fine ? "Instance.Resource.Disable" : "Instance.Resource.Enable");
            btnEd.Click += (_, _) => ViewModel.ToggleEntry(item.Entry);
            buttons.Add(btnEd);
        }

        var btnDelete = new MyIconButton
        {
            SvgIcon = "lucide/trash-2",
            LogoScale = 1.0d
        };
        btnDelete.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Delete");
        btnDelete.Click += (_, _) => _ = ViewModel.DeleteEntryAsync(
            item.Entry,
            btnDelete.LastClickKeyModifiers.HasFlag(KeyModifiers.Shift));
        buttons.Add(btnDelete);
        return buttons;
    }

    #endregion

    #region 多选

    private void SetSwipeSelected(int index, bool selected, bool animate)
    {
        LocalCompPageSupport.SetSwipeSelected(
            ViewModel.VisibleEntries,
            index,
            selected,
            animate,
            ViewModel.SetSelected,
            PanList);
    }

    private void RefreshSelectBar()
    {
        PanListBack.Margin = new Thickness(
            0d,
            0d,
            0d,
            ViewModel.IsSelectionVisible ? 95d : 15d);
        if (!ViewModel.IsSelectionVisible)
        {
            PanSelect.UpdateSelection(false, 0, ViewModel.SelectedText);
            return;
        }

        var isMod = _compType == Comp.CompType.Mod;
        var isSchematic = _compType == Comp.CompType.Schematic;
        PanSelect.UpdateButton.IsVisible = !isSchematic;
        PanSelect.UpdateButton.IsEnabled = ViewModel.CanUpdateSelected;
        PanSelect.EnableButton.IsVisible = isMod;
        PanSelect.DisableButton.IsVisible = isMod;
        PanSelect.EnableButton.IsEnabled = ViewModel.CanEnableSelected;
        PanSelect.DisableButton.IsEnabled = ViewModel.CanDisableSelected;
        PanSelect.FavoritesButton.IsVisible = !isSchematic;
        PanSelect.ShareButton.IsVisible = !isSchematic;
        PanSelect.FavoritesButton.IsEnabled = ViewModel.CanFavoriteAndShare;
        PanSelect.ShareButton.IsEnabled = ViewModel.CanFavoriteAndShare;
        PanSelect.DeleteButton.IsEnabled = ViewModel.SelectedPaths.Count > 0;
        PanSelect.UpdateSelection(
            true,
            ViewModel.SelectedPaths.Count,
            ViewModel.SelectedText);
    }

    private void UpdateSelection(Action update)
    {
        _swipeSelector.Cancel();
        update();
        LocalCompPageSupport.RefreshSelection(PanList, ViewModel.IsSelected);
        RefreshSelectBar();
    }

    private void DeleteSelected()
    {
        var permanent = PanSelect.DeleteButton.LastClickKeyModifiers.HasFlag(KeyModifiers.Shift);
        var targets = ViewModel.GetSelectedEntries();
        if (targets.Count > 0)
            _ = ViewModel.DeleteEntriesAsync(targets, permanent);
    }

    #endregion

    #region 更新

    private async Task ShowUpdateConfirmAsync(MyLocalModItem item)
    {
        var entry = item.Entry;
        var result = await DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Instance.Resource.Item.UpdateConfirm.Title"),
                Content = Lang.Text("Instance.Resource.Item.UpdateConfirm.Message", entry.Name)
                    + "\r\n\r\n"
                    + item.ViewModel.GetUpdateCompareDescription(),
                Buttons = DialogButtons.Create(
                    "Instance.Resource.Item.Update",
                    "Instance.Resource.Item.ViewChangelog",
                    "Common.Action.Cancel")
            });
        switch (result.Button)
        {
            case 1:
                await ViewModel.UpdateEntriesAsync([entry]);
                break;
            case 2:
                PageInstanceCompResourceViewModel.ShowUpdateLog(entry);
                break;
        }
    }

    private Task UpdateSelectedAsync()
    {
        return ViewModel.UpdateSelectedAsync();
    }

    private void ShowFavoritesMenu()
    {
        LocalCompPageSupport.ShowFavoritesMenu(
            ViewModel.GetFavoriteProjects(),
            PanSelect.FavoritesButton);
    }

    private void ShareSelected()
    {
        LocalCompPageSupport.ShareSelected(
            this,
            ViewModel.GetShareIds,
            ViewModel.ClearSelection,
            () => BuildList());
    }

    private async void ShowEntryInfo(LocalComp.LocalCompFile entry)
    {
        try
        {
            await ShowEntryInfoCoreAsync(entry);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "显示条目信息失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Item.Info.FailedTitle"));
        }
    }

    private int _infoRequest;

    private async Task ShowEntryInfoCoreAsync(LocalComp.LocalCompFile entry)
    {
        var request = ++_infoRequest;
        if (entry.State == LocalComp.LocalCompFile.LocalFileStatus.Unavailable)
        {
            await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Instance.Resource.Item.Info.FailedTitle"),
                    Content = Lang.Text(
                        "Instance.Resource.Item.Info.FailedMessage.WithDetail",
                        entry.FileUnavailableReason?.ToString() ?? string.Empty),
                    Buttons = DialogButtons.Ok
                });
            return;
        }

        if (entry.Comp is not null)
        {
            var instance = PageInstanceLeft.ResolveInstance();
            var loader = _compType == Comp.CompType.Mod
                ? LocalComp.GetCurrentVersionModLoader().FirstOrDefault()
                : Comp.CompLoaderType.Any;
            PageRouter.Navigate(
                PageIds.CompDetail,
                null,
                new CompDetailParameter(
                    entry.Comp,
                    _compType,
                    instance?.Info.VanillaName,
                    loader));
            return;
        }

        var lines = new List<string>();
        if (entry.IsFolder)
        {
            var folderPath = entry.ActualPath;
            if (!Directory.Exists(folderPath))
                lines.Add(Lang.Text("Instance.Resource.Item.Info.FolderNotFound"));
            else
                try
                {
                    var fileCount = await Task.Run(() =>
                    {
                        return Directory
                            .EnumerateFiles(
                                folderPath,
                                "*",
                                SearchOption.AllDirectories)
                            .TakeWhile(_ => Volatile.Read(ref _infoRequest) == request)
                            .Count(file => LocalComp.LocalCompFile.IsCompFile(file, _compType));
                    });
                    lines.Add(
                        fileCount switch
                        {
                            0 => Lang.Text("Instance.Resource.Item.Info.EmptyFolder"),
                            1 => Lang.Text("Instance.Resource.Item.Info.ContainsOne"),
                            _ => Lang.Text("Instance.Resource.Item.Info.ContainsMany", fileCount)
                        });
                }
                catch (Exception ex)
                {
                    lines.Add(Lang.Text("Instance.Resource.Item.Info.DetailedError") + ex.Message);
                }

            lines.Add(Lang.Text("Instance.Resource.Item.Info.Path", folderPath));
        }
        else
        {
            lines.AddRange(PageInstanceCompResourceViewModel.BuildInfoLines(entry));
        }

        if (IsSchematicFile(entry))
            try
            {
                HintService.Show(
                    Hints.Info(Lang.Text("Instance.Resource.Item.Info.LoadingDetail")));
                await Task.Run(entry.LoadNbtDataIfNeeded);
                AppendSchematicInfoLines(lines, entry);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, "加载原理图 NBT 数据失败");
                lines.Add(Lang.Text("Instance.Resource.Item.Info.DetailedError") + ex.Message);
            }

        if (request != _infoRequest) return;
        var showWebsite = !entry.IsFolder && !string.IsNullOrWhiteSpace(entry.Url);
        var showMcMod = !entry.IsFolder
            && _compType != Comp.CompType.Schematic
            && Lang.IsChineseMainland;
        var buttons = new List<string>();
        if (showWebsite)
            buttons.Add("Instance.Resource.Item.Info.OpenWebsite");
        if (showMcMod)
            buttons.Add("Instance.Resource.Item.Info.McMod");
        buttons.Add("Instance.Resource.Item.Info.Return");

        var result = await DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = entry.Name,
                Content = string.Join("\r\n", lines),
                Buttons = DialogButtons.Create([.. buttons])
            });
        var buttonIndex = result.Button;
        var actionIndex = 1;
        if (showWebsite)
        {
            if (buttonIndex == actionIndex)
            {
                try
                {
                    Basics.OpenPath(entry.Url!);
                }
                catch (Exception ex)
                {
                    InstancePageHelper.ReportError("Instance.Resource.Error.OperationFailed", ex);
                }

                return;
            }

            actionIndex++;
        }

        if (!showMcMod || buttonIndex != actionIndex)
            return;

        var searchName = (entry.Name ?? string.Empty).Replace(" ", "+");
        try
        {
            Basics.OpenPath("https://www.mcmod.cn/s?key=" + searchName + "&site=all&filter=0");
        }
        catch (Exception ex)
        {
            InstancePageHelper.ReportError("Instance.Resource.Error.OperationFailed", ex);
        }
    }

    private static bool IsSchematicFile(LocalComp.LocalCompFile entry)
    {
        return !entry.IsFolder
            && (entry.path.EndsWith(".litematic", StringComparison.OrdinalIgnoreCase)
                || entry.path.EndsWith(".schem", StringComparison.OrdinalIgnoreCase)
                || entry.path.EndsWith(".schematic", StringComparison.OrdinalIgnoreCase)
                || entry.path.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>把 WPF 原理图详情中的 NBT 字段追加到基础文件信息之后。</summary>
    private static void AppendSchematicInfoLines(
        List<string> lines,
        LocalComp.LocalCompFile entry)
    {
        lines.Add("");
        lines.Add(Lang.Text("Instance.Resource.Item.Schematic.DetailInfo"));

        if (entry.path.EndsWith(".litematic", StringComparison.OrdinalIgnoreCase))
        {
            if (entry.LitematicOriginalName is not null)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.OriginalName")
                    + entry.LitematicOriginalName);
            if (entry.LitematicVersion.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.Version")
                    + entry.LitematicVersion.Value);
            if (entry.LitematicEnclosingSize is not null)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.EnclosingSize")
                    + entry.LitematicEnclosingSize);
            if (entry.LitematicTotalBlocks.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.TotalBlocks")
                    + Lang.Number(entry.LitematicTotalBlocks.Value, "N0"));
            if (entry.LitematicTotalVolume.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.TotalVolume")
                    + Lang.Number(entry.LitematicTotalVolume.Value, "N0"));
            if (entry.LitematicRegionCount.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.RegionCount")
                    + entry.LitematicRegionCount.Value);
            if (entry.LitematicTimeCreated.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.CreatedTime")
                    + FormatTimestamp(entry.LitematicTimeCreated.Value));
            if (entry.LitematicTimeModified.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.ModifiedTime")
                    + FormatTimestamp(entry.LitematicTimeModified.Value));
            return;
        }

        if (entry.path.EndsWith(".schem", StringComparison.OrdinalIgnoreCase))
        {
            if (entry.SchemOriginalName is not null)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.OriginalName")
                    + entry.SchemOriginalName);
            if (entry.StructureGameVersion is not null)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.GameVersion")
                    + entry.StructureGameVersion);
            if (entry.SpongeVersion.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.SpongeVersion")
                    + entry.SpongeVersion.Value);
            if (entry.StructureDataVersion.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.DataVersion")
                    + entry.StructureDataVersion.Value);
        }
        else if (entry.path.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase))
        {
            if (entry.StructureAuthor is not null)
                lines.Add(Lang.Text("Instance.Resource.Item.Info.Author", entry.StructureAuthor));
            if (entry.StructureGameVersion is not null)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.GameVersion")
                    + entry.StructureGameVersion);
            if (entry.StructureDataVersion.HasValue)
                lines.Add(
                    Lang.Text("Instance.Resource.Item.Schematic.DataVersion")
                    + entry.StructureDataVersion.Value);
        }

        if (entry.LitematicEnclosingSize is not null)
            lines.Add(
                Lang.Text("Instance.Resource.Item.Schematic.EnclosingDimensions")
                + entry.LitematicEnclosingSize);
        if (entry.LitematicTotalBlocks.HasValue)
            lines.Add(
                Lang.Text("Instance.Resource.Item.Schematic.TotalBlocks")
                + Lang.Number(entry.LitematicTotalBlocks.Value, "N0"));
        if (entry.LitematicTotalVolume.HasValue)
            lines.Add(
                Lang.Text("Instance.Resource.Item.Schematic.TotalVolume")
                + Lang.Number(entry.LitematicTotalVolume.Value, "N0"));
        if (entry.LitematicRegionCount.HasValue)
            lines.Add(
                Lang.Text("Instance.Resource.Item.Schematic.RegionCount")
                + entry.LitematicRegionCount.Value);

        var fileType = entry.path.EndsWith(".schem", StringComparison.OrdinalIgnoreCase)
            ? "Instance.Resource.Item.Schematic.FileType.Sponge"
            : entry.path.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase)
                ? "Instance.Resource.Item.Schematic.FileType.Nbt"
                : "Instance.Resource.Item.Schematic.FileType.Mcedit";
        lines.Add(Lang.Text("Instance.Resource.Item.Schematic.FileType", Lang.Text(fileType)));
    }

    private static string FormatTimestamp(long unixMilliseconds)
    {
        try
        {
            return Lang.Date(
                DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds).ToLocalTime().DateTime);
        }
        catch
        {
            return unixMilliseconds.ToString();
        }
    }

    private static void DownloadNewForSchematic()
    {
        var instance = PageInstanceLeft.ResolveInstance();
        if (instance is not null)
        {
            var folder = Path.Combine(
                instance.PathIndie,
                LocalComp.GetPathNameByCompType(Comp.CompType.Mod));
            PageDownloadCompDetail.SetCachedFolder(Comp.CompType.Mod, folder);
            PageRouter.Navigate(
                PageIds.Download,
                SubPageIds.DownloadMod,
                new CompSearchContext(
                    instance.Info.VanillaName,
                    LocalComp.GetCurrentVersionModLoader().FirstOrDefault()));
            return;
        }

        PageRouter.Navigate(PageIds.Download, SubPageIds.DownloadMod);
    }

    #endregion

    #region 管理

    private async void InstallFromFiles(IReadOnlyList<string>? files = null)
    {
        if (!BtnManageInstall.IsEnabled)
            return;
        BtnManageInstall.IsEnabled = BtnHintInstall.IsEnabled = false;
        try
        {
            var (filterKey, titleKey) = _compType switch
            {
                Comp.CompType.ResourcePack => (
                    "Instance.Resource.Install.FileDialog.ResourcePack.Filter",
                    "Instance.Resource.Install.FileDialog.ResourcePack.Title"),
                Comp.CompType.Shader => (
                    "Instance.Resource.Install.FileDialog.Shader.Filter",
                    "Instance.Resource.Install.FileDialog.Shader.Title"),
                Comp.CompType.Schematic => (
                    "Instance.Resource.Install.FileDialog.Schematic.Filter",
                    "Instance.Resource.Install.FileDialog.Schematic.Title"),
                _ => (
                    "Instance.Resource.Install.FileDialog.Mod.Filter",
                    "Instance.Resource.Install.FileDialog.Mod.Title")
            };
            files ??= await SystemDialogs.SelectFilesAsync(
                Lang.Text(filterKey),
                Lang.Text(titleKey));
            if (files.Count != 0)
                await ViewModel.InstallFilesAsync(files);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }
        finally
        {
            BtnManageInstall.IsEnabled = BtnHintInstall.IsEnabled = true;
        }
    }

    private void DownloadNew()
    {
        var instance = PageInstanceLeft.ResolveInstance();
        if (instance is not null)
        {
            var folder = Path.Combine(
                instance.PathIndie,
                LocalComp.GetPathNameByCompType(_compType));
            PageDownloadCompDetail.SetCachedFolder(_compType, folder);
        }

        var subType = _compType switch
        {
            Comp.CompType.ResourcePack => SubPageIds.DownloadResourcePack,
            Comp.CompType.Shader => SubPageIds.DownloadShader,
            Comp.CompType.Schematic => SubPageIds.DownloadWorld,
            _ => SubPageIds.DownloadMod
        };
        if (instance is null)
        {
            PageRouter.Navigate(PageIds.Download, subType);
            return;
        }

        var loader = _compType == Comp.CompType.Mod
            ? LocalComp.GetCurrentVersionModLoader().FirstOrDefault()
            : Comp.CompLoaderType.Any;
        PageRouter.Navigate(
            PageIds.Download,
            subType,
            new CompSearchContext(instance.Info.VanillaName, loader));
    }

    private async Task ExportInfoAsync()
    {
        BtnManageInfoExport.IsEnabled = false;
        try
        {
            await ViewModel.ExportInfoAsync();
        }
        finally
        {
            BtnManageInfoExport.IsEnabled = true;
        }
    }

    private bool OnFileDropped(IReadOnlyList<string> paths)
    {
        if (ViewModel.IsChangingFiles || !ReferenceEquals(PageRouter.CurrentPage, this))
            return false;

        if (!ViewModel.AcceptDrop(paths, out var accepted))
            return false;

        InstallFromFiles(accepted);
        return true;
    }

    #endregion

    #region ICompLocalPage

    public bool LoadProgressVisible
    {
        get => Load.ShowProgress;
        set => Load.ShowProgress = value;
    }

    public string? CurrentFolderPath => ViewModel.IsFolderView ? ViewModel.CurrentFolderPath : null;

    public void SetLoadText(string key)
    {
        Load.SetLocalizedValue(MyLoading.TextProperty, key);
    }

    public void RefreshUpdateInfo()
    {
        BuildList(true);
    }

    public void RefreshModList()
    {
        ReloadList(true);
    }

    #endregion
}

internal sealed class LocalCompList : ItemsControl
{
    public LocalCompList()
    {
        ClipToBounds = false;
        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel());
    }

    internal Func<LocalComp.LocalCompFile, MyLocalModItem> CreateRow { private get; set; } = null!;

    internal Action<MyLocalModItem, LocalComp.LocalCompFile> PrepareRow { private get; set; } =
        null!;

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = item switch
        {
            LocalComp.LocalCompFile
            {
                IsFolder: false, State: LocalComp.LocalCompFile.LocalFileStatus.Fine
            } => "Enabled",
            LocalComp.LocalCompFile
            {
                IsFolder: false, State: LocalComp.LocalCompFile.LocalFileStatus.Disabled
            } => "Disabled",
            _ => DefaultRecycleKey
        };
        return true;
    }

    protected override Control CreateContainerForItemOverride(
        object? item,
        int index,
        object? recycleKey)
    {
        return CreateRow((LocalComp.LocalCompFile)item!);
    }

    protected override void PrepareContainerForItemOverride(
        Control container,
        object? item,
        int index)
    {
        PrepareRow((MyLocalModItem)container, (LocalComp.LocalCompFile)item!);
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        ((MyLocalModItem)container).ClearEntry();
    }
}