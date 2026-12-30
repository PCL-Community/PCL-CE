using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Install.Selection;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Install;
using PCL.Views.Pages.Download;

namespace PCL.Views.Pages.Instance;

/// <summary>
/// 实例安装/修改页：进入后直接展示当前实例的加载器选择，点击 Minecraft 卡片回到版本列表。 本地 API 识别/清理与已有实例加载器回填分别委托给
/// <see cref="IInstanceLocalApiManager" /> 与 <see cref="IExistingInstanceSelectionHydrator" />
/// 。
/// </summary>
public partial class PageInstanceInstall : MyPageRight, IRefreshable
{
    private static readonly Loading.LoaderBase[] ComponentLoaders =
    [
        CompDownloadLoaders.DlFabricApiLoader,
        CompDownloadLoaders.DlLegacyFabricApiLoader,
        CompDownloadLoaders.DlOptiFabricLoader,
        GameDownload.DlLabyModListLoader
    ];

    private readonly IExistingInstanceSelectionHydrator _hydrator;
    private readonly IInstanceLocalApiManager _localApiManager;
    private readonly InstallLoaderSelector _selector;
    private readonly bool _uiBuilt;
    private readonly PageInstanceInstallViewModel _vm = new();
    private Task<ExistingInstanceApiSnapshot>? _apiScan;

    private ExistingInstanceApiSnapshot _apiSnapshot = new();
    private string _baselineInfo = "";
    private bool _componentEventsSubscribed;
    private Loading.LoaderCombo<string>? _installCombo;
    private McInstance? _instance;
    private string _instanceFolder = "";
    private bool _restartLoaders;
    private int _selectionRevision;
    private string _versionIcon = $"{LauncherPaths.ImageRoot}Icons/NoIcon.png";

    public PageInstanceInstall()
        : this(
            InstallLoaderSelectorFactory.CreateDefault(),
            new ExistingInstanceSelectionHydrator(),
            new InstanceLocalApiManager())
    {
    }

    [ActivatorUtilitiesConstructor]
    public PageInstanceInstall(
        IInstallLoaderSelectorFactory selectorFactory,
        IExistingInstanceSelectionHydrator hydrator,
        IInstanceLocalApiManager localApiManager)
    {
        _hydrator = hydrator;
        _localApiManager = localApiManager;

        InitializeComponent();
        DataContext = _vm;
        PanScroll = PanBack;
        _selector = selectorFactory.Create(
            LoaderCardsView.Host,
            OnSelectionChanged,
            _vm.Selection);
        _vm.SetSelectedInfoProvider(BuildSelectedInfo);
        _uiBuilt = true;

        VersionList.Initialize(DownloadVersionListMode.Install, OnVersionSelected, true);
        VersionList.Activate();

        disabledPageAnimControls.Add(BtnStart);
        CardMinecraft.PreviewSwap += (_, e) =>
        {
            ExitSelection();
            e.handled = true;
        };

        BtnStart.Click += (_, _) => _ = StartInstallAsync();

        SubscribeComponentLoaders();

        PageLoaderInit(
            LoadMinecraft,
            PanLoad,
            PanAllBack,
            null,
            GameDownload.dlClientListLoader,
            _ => EnterCurrentSelection(false));
        PanMinecraft.IsVisible = false;
        PanSelect.IsVisible = false;
    }

    private bool CanAnimateStage =>
        ContainerAnimation.CanAnimate(this)
        && PanMinecraft.IsLoaded
        && PanSelect.IsLoaded;

    private string StageAnimationKey => "InstanceInstall Stage " + pageUuid;

    private bool IsInstanceVersionSelected =>
        _instance is not null
        && string.Equals(_vm.VersionName, _instance.Info.VanillaName, StringComparison.Ordinal);

    public void Refresh()
    {
        if (!_uiBuilt || _vm.IsInstalling)
            return;

        ReloadInstance(InstancePageHelper.ResolveInstance(null));
        if (_instance is null)
        {
            UpdateSummary(null);
            UpdateActionAvailability();
            ExitSelection();
            return;
        }

        _restartLoaders = true;
        PageLoaderRestart();
        if (GameDownload.dlClientListLoader.State == LoadState.Finished)
            EnterCurrentSelection(true);
    }

    public void Reload()
    {
        Refresh();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        SubscribeComponentLoaders();
        _selector.Activate();
        VersionList.Activate();
        ReloadInstance(InstancePageHelper.ResolveInstance(parameter));
        if (_instance is null)
        {
            UpdateSummary(null);
            UpdateActionAvailability();
            ExitSelection();
            return;
        }

        _vm.IsInstalling = false;
        _selector.SetInstalling(false);
        if (GameDownload.dlClientListLoader.State != LoadState.Finished)
            return;

        EnterCurrentSelection(false);
    }

    public override void OnNavigatedFrom()
    {
        _selectionRevision++;
        _apiScan = null;
        UnsubscribeComponentLoaders();
        _selector.Deactivate();
        VersionList.Deactivate();
    }

    private void SubscribeComponentLoaders()
    {
        if (_componentEventsSubscribed)
            return;
        _componentEventsSubscribed = true;
        foreach (var loader in ComponentLoaders)
            loader.OnStateChangedUi += OnComponentListStateChanged;
    }

    private void UnsubscribeComponentLoaders()
    {
        if (!_componentEventsSubscribed)
            return;
        _componentEventsSubscribed = false;
        foreach (var loader in ComponentLoaders)
            loader.OnStateChangedUi -= OnComponentListStateChanged;
    }

    private void UpdateSummary(McInstance? instance, bool resetVersion = true)
    {
        if (instance is null)
        {
            _vm.InstanceName = "";
            _vm.CurrentInfo = "";
            _vm.RefreshSelectedInfo();
            if (resetVersion)
                _vm.VersionName = "";
            return;
        }

        _vm.InstanceName = instance.Name;
        if (resetVersion)
        {
            _vm.VersionName = instance.Info.VanillaName;
            _vm.VersionUrl = instance.JsonObject?["url"]?.ToString();
        }

        _vm.CurrentInfo = _hydrator.FormatInstanceLoaders(instance);
        if (!_vm.IsSelecting)
            _vm.RefreshSelectedInfo();
    }

    private void EnterCurrentSelection(bool forceRestartLoaders)
    {
        if (!_uiBuilt || _instance is null)
            return;

        _ = BeginSelectionAsync(
            false,
            _instance.Info.VanillaName,
            _instance.JsonObject?["url"]?.ToString(),
            $"{LauncherPaths.ImageRoot}Blocks/Grass.png",
            forceRestartLoaders,
            true);
    }

    private void ReloadInstance(McInstance? resolved)
    {
        _selectionRevision++;
        _apiScan = null;
        _instance = resolved is null ? null : new McInstance(resolved.PathInstance);
    }

    private async Task BeginSelectionAsync(
        bool reset,
        string? versionName = null,
        string? versionUrl = null,
        string? versionIcon = null,
        bool forceRestartLoaders = false,
        bool captureBaseline = false)
    {
        if (_instance is null || _vm.IsInstalling)
            return;

        if (!_componentEventsSubscribed)
            return;

        var revision = ++_selectionRevision;
        var instance = _instance;
        _vm.IsSelecting = false;
        _vm.CanStartInstall = false;
        try
        {
            _apiScan ??= Task.Run(() => _localApiManager.Scan(
                instance,
                CompDownloadLoaders.DlFabricApiLoader.output,
                CompDownloadLoaders.DlLegacyFabricApiLoader.output,
                CompDownloadLoaders.DlOptiFabricLoader.output));
            var snapshot = await _apiScan;
            if (revision != _selectionRevision || instance != _instance)
                return;
            _apiSnapshot = snapshot;
        }
        catch (Exception ex)
        {
            if (revision != _selectionRevision) return;
            _apiScan = null;
            LauncherCommon.Log(ex, "识别实例本地 API 文件失败");
            ExitSelection();
            return;
        }

        _vm.IsSelecting = true;

        var info = _instance.Info;
        _vm.InstanceName = _instance.Name;
        var selectedName = string.IsNullOrEmpty(versionName) ? info.VanillaName : versionName;
        _vm.VersionName = selectedName;
        _vm.VersionUrl = versionUrl ?? _instance.JsonObject?["url"]?.ToString();
        _versionIcon = versionIcon ?? $"{LauncherPaths.ImageRoot}Blocks/Grass.png";
        _vm.MinecraftIcon = _versionIcon;

        var restoreExisting = string.Equals(
            selectedName,
            info.VanillaName,
            StringComparison.Ordinal);
        _selector.SetMinecraft(
            selectedName,
            _vm.VersionUrl,
            true,
            forceRestartLoaders || _restartLoaders,
            restoreExisting && info.HasFabric && info.HasOptiFine);
        _restartLoaders = false;
        if (restoreExisting)
        {
            _selector.ApplyExisting(_instance);
            SyncExistingComponents();
        }

        if (captureBaseline)
        {
            _baselineInfo = _hydrator.FormatSelectionSummary(_selector.Selection, selectedName);
            _vm.CurrentInfo = _baselineInfo;
        }

        _vm.SetAction(
            reset ? "Instance.Install.Action.StartReset" : "Instance.Install.Action.StartModify");
        OnSelectionChanged();
        ShowSelectStage();
    }

    private void ExitSelection()
    {
        if (_vm.IsInstalling)
            return;
        _selectionRevision++;
        _vm.IsSelecting = false;
        _selector.ClearAll();
        WarningsView.SetWarnings(new InstallLoaderWarningState());
        _vm.RefreshSelectedInfo();
        _vm.SetAction("Instance.Install.Action.StartModify");
        BtnStart.SvgIcon = "lucide/download";
        _vm.CanStartInstall = false;
        ShowSummaryStage();
        UpdateActionAvailability();
    }

    /// <summary>切换到加载器选择阶段，对应 WPF 的 EnterSelectPage。</summary>
    private void ShowSelectStage()
    {
        _vm.IsSelecting = true;
        disabledPageAnimControls.Remove(BtnStart);
        BtnStart.Show = true;
        ShowBackHint();
        if (PanSelect.IsVisible && !PanMinecraft.IsVisible)
            return;

        var wasSelectVisible = PanSelect.IsVisible;
        AnimationService.CancelAnimationByName(StageAnimationKey);
        PanSelect.IsVisible = true;
        PanBack?.ScrollToHome();
        _selector.CollapseAll();
        ResetAnimControls(PanSelect);

        if (!CanAnimateStage)
        {
            PanMinecraft.IsVisible = false;
            PanMinecraft.Opacity = 1d;
            PanSelect.Opacity = 1d;
            PanBack?.IsHitTestVisible = true;
            return;
        }

        if (!wasSelectVisible)
            PanSelect.Opacity = 0d;
        PanBack?.IsHitTestVisible = false;
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(PanMinecraft, -PanMinecraft.Opacity, 100, 10),
                new ActionAnimation(() => PanBack?.ScrollToHome(), true),
                new OpacityAnimation(PanSelect, 1d - PanSelect.Opacity, 250, 150),
                new ActionAnimation(
                    () =>
                    {
                        PanMinecraft.IsVisible = false;
                        PanMinecraft.Opacity = 1d;
                        PanBack?.IsHitTestVisible = true;
                    },
                    true)
            },
            StageAnimationKey,
            true);
    }

    /// <summary>切换到 Minecraft 版本列表阶段，对应 WPF 的 ExitSelectPage。</summary>
    private void ShowSummaryStage(bool animate = true)
    {
        _vm.IsSelecting = false;
        if (!disabledPageAnimControls.Contains(BtnStart))
            disabledPageAnimControls.Add(BtnStart);
        BtnStart.Show = false;
        VersionList.Rebuild();
        if (PanMinecraft.IsVisible && !PanSelect.IsVisible)
            return;

        var wasMinecraftVisible = PanMinecraft.IsVisible;
        AnimationService.CancelAnimationByName(StageAnimationKey);
        PanMinecraft.IsVisible = true;
        PanBack?.ScrollToHome();
        ResetAnimControls(PanMinecraft);

        if (!animate || !CanAnimateStage)
        {
            PanSelect.IsVisible = false;
            PanSelect.Opacity = 1d;
            PanMinecraft.Opacity = 1d;
            PanBack?.IsHitTestVisible = true;
            return;
        }

        if (!wasMinecraftVisible)
            PanMinecraft.Opacity = 0d;
        PanBack?.IsHitTestVisible = false;
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(PanSelect, -PanSelect.Opacity, 90, 10),
                new ActionAnimation(() => PanBack?.ScrollToHome(), true),
                new OpacityAnimation(PanMinecraft, 1d - PanMinecraft.Opacity, 150, 100),
                new ActionAnimation(
                    () =>
                    {
                        PanSelect.IsVisible = false;
                        PanSelect.Opacity = 1d;
                        PanBack?.IsHitTestVisible = true;
                    },
                    true)
            },
            StageAnimationKey,
            true);
    }

    private void ResetAnimControls(Control panel)
    {
        foreach (var control in GetAllAnimControls(panel))
        {
            if (control is MyExtraTextButton)
                continue;
            if (control is not MyListItem)
                control.IsHitTestVisible = true;
            control.Opacity = 1d;
            if (control.RenderTransform is TranslateTransform)
                control.RenderTransform = null;
        }
    }

    private static void ShowBackHint()
    {
        if (States.Hint.InstallPageBack)
            return;
        States.Hint.InstallPageBack = true;
        HintService.Show(Hints.Info(Lang.Text("Download.Install.Hint.MinecraftBack")));
    }

    private void UpdateActionAvailability()
    {
        if (_instance is not null)
            return;
        _vm.CanStartInstall = false;
        _vm.IsSelecting = false;
        PanMinecraft.IsVisible = true;
        PanSelect.IsVisible = false;
        BtnStart.Show = false;
    }

    private void OnSelectionChanged()
    {
        if (_selector is null || _instance is null || !_vm.IsSelecting)
            return;

        var isReset = IsCurrentSelection();
        _vm.RefreshSelectedInfo();
        _vm.SetAction(
            isReset
                ? "Instance.Install.Action.StartReset"
                : "Instance.Install.Action.StartModify");
        BtnStart.SvgIcon = isReset ? "lucide/rotate-ccw" : "lucide/pencil";
        _vm.CanStartInstall = !_vm.IsInstalling && !string.IsNullOrEmpty(_vm.VersionName);
        _vm.VersionIcon = McInstallFlow.ResolveSelectionIcon(_selector.Selection, _versionIcon);
        WarningsView.SetWarnings(_selector.GetWarningFlags());
    }

    private bool IsCurrentSelection()
    {
        if (_instance is null || string.IsNullOrEmpty(_baselineInfo))
            return false;
        return string.Equals(
            _hydrator.FormatSelectionSummary(_selector.Selection, _vm.VersionName),
            _baselineInfo,
            StringComparison.Ordinal);
    }

    private string BuildSelectedInfo()
    {
        if (_instance is null)
            return string.Empty;
        if (!_vm.IsSelecting)
            return _vm.CurrentInfo;

        var selectedInfo = _hydrator.FormatSelectionSummary(_selector.Selection, _vm.VersionName);
        return IsCurrentSelection() || string.IsNullOrEmpty(_baselineInfo)
            ? selectedInfo
            : $"{_baselineInfo} → {selectedInfo}";
    }

    private void OnVersionSelected(JsonObject version)
    {
        if (_instance is null)
            return;

        var versionName = version["id"]?.ToString() ?? "";
        if (string.IsNullOrEmpty(versionName))
            return;

        _ = BeginSelectionAsync(
            false,
            versionName,
            version["url"]?.ToString(),
            DownloadVersionList.GetVersionIcon(version));
    }

    private void OnComponentListStateChanged(
        Loading.LoaderBase loader,
        LoadState newState,
        LoadState oldState)
    {
        if (newState is LoadState.Waiting or LoadState.Loading)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_componentEventsSubscribed
                || !_vm.IsSelecting
                || _instance is null
                || _vm.IsInstalling)
                return;
            SyncExistingComponents();
        });
    }

    private void SyncExistingComponents()
    {
        if (_instance is null || !IsInstanceVersionSelected)
            return;

        var labyChanged = _hydrator.TryResolveExistingLabyMod(
            _instance,
            _selector.Selection,
            GameDownload.DlLabyModListLoader.output.Value);

        var apisChanged = _localApiManager.ApplyMatchedApis(
            _instance,
            _apiSnapshot,
            _selector.Selection,
            CompDownloadLoaders.DlFabricApiLoader.output,
            CompDownloadLoaders.DlLegacyFabricApiLoader.output,
            CompDownloadLoaders.DlOptiFabricLoader.output);
        if (labyChanged || apisChanged)
            _selector.RefreshAll();
    }

    private async Task StartInstallAsync()
    {
        if (_instance is null || _vm.IsInstalling || !_vm.CanStartInstall)
            return;
        if (_instance.Info.HasQuilt)
        {
            HintService.Show(Hints.Info(Lang.Text("Instance.Overall.Reset.QuiltUnsupported")));
            return;
        }

        if (string.IsNullOrEmpty(_vm.VersionName))
        {
            await BeginSelectionAsync(false);
            return;
        }

        if (IsInstanceVersionSelected)
            _hydrator.TryResolveExistingLabyMod(
                _instance,
                _selector.Selection,
                GameDownload.DlLabyModListLoader.output.Value);

        var instance = _instance;
        var selection = _selector.Selection;
        var isReset = IsCurrentSelection();

        if (selection.HasMainLoader
            && Config.Launch.IndieSolutionV2 is 0 or 2
            && !await McInstallFlow.ConfirmInstanceIsolationAsync())
            return;

        if (isReset)
        {
            var reset = await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Instance.Install.Reset.Title"),
                    Content = Lang.Text("Instance.Install.Reset.Message"),
                    Buttons = DialogButtons.ContinueCancel
                });
            if (reset.Button == 2)
                return;
        }

        _localApiManager.DeleteNonIsolatedLabyModFolder(instance);
        var request = new McInstallRequest
        {
            targetInstanceName = instance.Name,
            targetInstanceFolder = instance.PathInstance,
            minecraftJson = _vm.VersionUrl ?? instance.JsonObject?["url"]?.ToString(),
            minecraftName = _vm.VersionName
        };
        selection.ApplyTo(request);
        _localApiManager.StripUnchangedApiDownloads(request, selection, _apiSnapshot);

        _instanceFolder = instance.PathInstance;
        _installCombo = McInstallFlow.TryStart(
            request,
            true,
            () =>
                $"{instance.Name} {Lang.Text(isReset ? "Common.Action.Reset" : "Common.Action.Modify")}",
            instance.PathInstance,
            "开始实例修改失败",
            (loader, newState) => OnInstallStateChanged(loader, newState, isReset));
        if (_installCombo is null)
            return;

        _vm.IsInstalling = true;
        _selector.SetInstalling(true);
        _vm.CanStartInstall = false;
        _localApiManager.DeleteReplacedApiFiles(selection, _apiSnapshot);
        PageRouter.Navigate(PageIds.Launch);
    }

    private void OnInstallStateChanged(
        Loading.LoaderBase loader,
        LoadState newState,
        bool isReset)
    {
        if (newState is LoadState.Waiting or LoadState.Loading)
            return;

        _vm.IsInstalling = false;
        _selector.SetInstalling(false);
        McInstallRecovery.HandleTerminalState(loader, _instanceFolder, true);
        _installCombo = null;

        var finishedName = _instance?.Name ?? "";
        if (newState == LoadState.Finished)
        {
            HintService.Show(
                Hints.Success(
                    Lang.Text(
                        "Common.Status.TaskSuccess",
                        $"{finishedName} {Lang.Text(isReset ? "Common.Action.Reset" : "Common.Action.Modify")}")));
            InstanceList.mcInstanceListForceRefresh = true;
            McInstallFlow.ApplyFinished(finishedName);
            RefreshInstanceAfterInstall();
            return;
        }

        var error = newState == LoadState.Aborted
            ? Lang.Text("Minecraft.Download.Error.InstallationCanceled")
            : loader.Error?.Message ?? Lang.Text("Instance.Install.Error.OperationFailed");
        BtnStart.Show = true;
        UpdateActionAvailability();
        OnSelectionChanged();
        HintService.Show(Hints.Error(error));
    }

    private void RefreshInstanceAfterInstall()
    {
        if (string.IsNullOrEmpty(_instanceFolder))
            return;

        try
        {
            _apiScan = null;
            _instance = new McInstance(_instanceFolder);
            EnterCurrentSelection(false);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "实例修改完成后刷新状态失败");
        }
    }
}