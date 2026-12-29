using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.Utils.Validate;
using PCL.Install.Selection;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Minecraft;
using PCL.UI.Install;

namespace PCL.Views.Pages.Download;

/// <summary>
/// 下载安装页：选择 Minecraft 版本后进入配置阶段，通过 <see cref="InstallLoaderSelector" /> 选择 11
/// 种加载器与附属组件，并执行合并安装。提交后立即回到版本选择，进度与取消在下载任务栏。 安装失败或取消后由 <see cref="McInstallRecovery" />
/// 清理本次安装创建的路径，可用同名实例重试。
/// </summary>
public partial class PageDownloadInstall : MyPageRight, IPageView, IRefreshable
{
    private readonly IInstanceDefaultNameGenerator _defaultNameGenerator;
    private readonly InstallLoaderSelector _selector;
    private readonly bool _uiBuilt;
    private readonly MinecraftVersionCatalog _versions;
    private readonly PageDownloadInstallViewModel _vm = new();
    private bool _instanceNameEdited;
    private Task? _nameLookup;
    private (string? Folder, string BaseName)? _nameSource;
    private bool _restartLoaders;
    private bool _startingInstall;
    private bool _updatingInstanceName;
    private JsonObject? _version;
    private string _versionIcon = $"{LauncherPaths.ImageRoot}Icons/NoIcon.png";
    private string? _waitingVersionName;

    public PageDownloadInstall()
        : this(
            InstallLoaderSelectorFactory.CreateDefault(),
            new InstanceDefaultNameGenerator())
    {
    }

    [ActivatorUtilitiesConstructor]
    public PageDownloadInstall(
        IInstallLoaderSelectorFactory selectorFactory,
        IInstanceDefaultNameGenerator defaultNameGenerator)
    {
        _defaultNameGenerator = defaultNameGenerator;
        InitializeComponent();
        DataContext = _vm;
        PanScroll = PanBack;
        BtnStart.Show = false;
        _selector = selectorFactory.Create(
            LoaderCardsView.Host,
            OnSelectionChanged,
            _vm.Selection);
        _uiBuilt = true;

        Grid.SetIsSharedSizeScope(PanSelectStage, true);
        _versions = new MinecraftVersionCatalog(
            PanSelectStage,
            DownloadVersionListMode.Install,
            SelectVersion);
        _versions.Rebuilt += () => TrySelectWaitingVersion();

        PageLoaderInit(
            LoadMinecraft,
            PanLoad,
            PanContent,
            null,
            GameDownload.dlClientListLoader);

        TextInstanceName.ValidatedTextChanged += (_, _) => UpdateLocation();
        TextInstanceName.TextChanging += (_, _) =>
        {
            if (!_updatingInstanceName && _version is not null)
                _instanceNameEdited = true;
        };
        TextInstanceName.TextChanged += (_, _) => UpdateLocation();
        TextInstanceName.KeyDown += OnInstanceNameKeyDown;
        BtnReselect.Click += (_, _) => ShowSelectStage();
        BtnStart.Click += (_, _) => _ = StartInstallAsync();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        PanBack?.ScrollToHome();
        GameFolders.McFolderListLoader.PreviewFinish -= OnMcFolderListPreviewFinish;
        GameFolders.McFolderListLoader.PreviewFinish += OnMcFolderListPreviewFinish;
        _waitingVersionName = null;
        _versions.Activate();
        switch (parameter)
        {
            case JsonObject version:
            {
                SelectVersion(version);
                break;
            }

            case string versionName when !string.IsNullOrWhiteSpace(versionName):
            {
                _waitingVersionName = versionName;
                if (!TrySelectWaitingVersion())
                    ShowSelectStage();
                break;
            }

            default:
            {
                ShowSelectStage();
                break;
            }
        }
    }

    public override void OnNavigatedFrom()
    {
        _selector.Deactivate();
        _versions.Deactivate();
        GameFolders.McFolderListLoader.PreviewFinish -= OnMcFolderListPreviewFinish;
    }

    public void Refresh()
    {
        if (!_uiBuilt)
            return;
        _versions.Refresh();
        if (_version is null)
            _restartLoaders = true;
        else
            _selector.SetMinecraft(_vm.VersionName, _vm.VersionUrl, false);
    }

    private void OnMcFolderListPreviewFinish(Loading.LoaderBase loader)
    {
        Dispatcher.UIThread.Post(() =>
        {
            RefreshInstanceNameIfNeeded();
            UpdateLocation();
            if (_versions.HasVersions)
                TrySelectWaitingVersion();
        });
    }

    /// <summary>退出安装配置阶段，回到版本选择。</summary>
    public void ExitSelectPage()
    {
        if (_vm.IsConfigStageVisible)
            ShowSelectStage();
    }

    #region 版本选择阶段

    private bool TrySelectWaitingVersion()
    {
        if (string.IsNullOrEmpty(_waitingVersionName))
            return false;
        if (GameDownload.dlClientListLoader.output.Value?["versions"] is not JsonArray versions)
            return false;
        var version = versions
            .OfType<JsonObject>()
            .FirstOrDefault(entry =>
                string.Equals(
                    entry["id"]?.ToString(),
                    _waitingVersionName,
                    StringComparison.Ordinal));
        if (version is null)
        {
            _waitingVersionName = null;
            return false;
        }

        _waitingVersionName = null;
        SelectVersion(version);
        return true;
    }

    private void ShowSelectStage()
    {
        var animate = _vm.IsConfigStageVisible
            && PageState is PageStates.ContentEnter or PageStates.ContentStay
            && ContainerAnimation.CanAnimate(this)
            && PanSelectStage?.IsLoaded == true
            && PanConfigStage?.IsLoaded == true;
        AnimationService.CancelAnimationByName("Install Stage Switch");
        _vm.IsConfigStageVisible = false;
        if (PanSelectStage is not null)
        {
            PanSelectStage.IsVisible = true;
            if (animate)
            {
                PanSelectStage.Opacity = 0d;
                PanSelectStage.RenderTransform = new TranslateTransform(-40d, 0d);
                AnimationService.Run(
                    new List<IAnimation>
                    {
                        new OpacityAnimation(PanSelectStage, 1d, 100),
                        new TranslateXAnimation(
                            PanSelectStage,
                            40d,
                            200,
                            0,
                            new FluentEaseOut(EasePower.ExtraStrong))
                    },
                    "Install Stage Switch");
            }
            else
            {
                PanSelectStage.Opacity = 1d;
                PanSelectStage.RenderTransform = null;
            }
        }

        PanContent?.Margin = new Thickness(25d, 10d, 25d, 25d);
        _instanceNameEdited = false;
        _nameSource = null;
        _nameLookup = null;
        _version = null;
        _versionIcon = $"{LauncherPaths.ImageRoot}Icons/NoIcon.png";
        _vm.VersionName = "";
        _vm.VersionUrl = null;
        _vm.VersionIcon = _versionIcon;
        _vm.CanStartInstall = false;
        _selector.Deactivate();
        if (_selector.MinecraftName is not null)
            _selector.SetMinecraft(null, null);
        BtnStart.Show = false;
        UpdateLocation();
        PanBack?.ScrollToHome();
    }

    private void ShowConfigStage()
    {
        var animate = !_vm.IsConfigStageVisible
            && PageState is PageStates.ContentEnter or PageStates.ContentStay
            && ContainerAnimation.CanAnimate(this)
            && PanSelectStage?.IsLoaded == true
            && PanConfigStage?.IsLoaded == true;
        AnimationService.CancelAnimationByName("Install Stage Switch");
        PanSelectStage?.IsVisible = false;
        _vm.IsConfigStageVisible = true;
        if (PanConfigStage is not null)
        {
            if (animate)
            {
                PanConfigStage.Opacity = 0d;
                PanConfigStage.RenderTransform = new TranslateTransform(40d, 0d);
                AnimationService.Run(
                    new List<IAnimation>
                    {
                        new OpacityAnimation(PanConfigStage, 1d, 100),
                        new TranslateXAnimation(
                            PanConfigStage,
                            -40d,
                            200,
                            0,
                            new FluentEaseOut(EasePower.ExtraStrong))
                    },
                    "Install Stage Switch");
            }
            else
            {
                PanConfigStage.Opacity = 1d;
                PanConfigStage.RenderTransform = null;
            }
        }

        PanContent?.Margin = new Thickness(25d, 10d, 25d, 40d);
        BtnStart.Show = true;
        UpdateLocation();
        PanBack?.ScrollToHome();
    }

    private void SelectVersion(JsonObject version)
    {
        _waitingVersionName = null;
        _version = version;
        _vm.VersionName = version["id"]?.ToString() ?? "";
        _vm.VersionUrl = version["url"]?.ToString();
        _versionIcon = DownloadVersionList.GetVersionIcon(version);
        _vm.VersionIcon = _versionIcon;
        if (string.IsNullOrEmpty(_vm.VersionName))
        {
            ShowSelectStage();
            return;
        }

        _instanceNameEdited = false;
        _nameSource = (GameFolders.mcFolderSelected, _vm.VersionName);
        _ = SetDefaultInstanceNameAsync(_nameSource.Value.Folder, _nameSource.Value.BaseName);
        _selector.Activate();
        _selector.SetMinecraft(
            _vm.VersionName,
            _vm.VersionUrl,
            forceRestartLoaders: _restartLoaders);
        _restartLoaders = false;
        ShowConfigStage();
    }

    private async Task SetDefaultInstanceNameAsync(string? folder, string baseName)
    {
        var initialText = TextInstanceName.Text;
        var needsValidator = TextInstanceName.ValidateRules.Count == 0;
        var lookup = Task.Run(() =>
        {
            var name = InstanceDefaultNameGenerator.GetAvailableName(folder, baseName);
            var validator = needsValidator
                ? new FolderNameValidator(ignoreSameNameInParentFolder: true)
                : null;
            return (name, validator, validator?.Validate(name));
        });
        _nameLookup = lookup;
        try
        {
            var (name, validator, result) = await lookup;
            if (_nameLookup != lookup) return;

            if (validator is not null) TextInstanceName.ValidateRules.Add(validator);
            if (!_instanceNameEdited && TextInstanceName.Text == initialText)
            {
                _updatingInstanceName = true;
                TextInstanceName.Text = name;
            }
            else
            {
                _instanceNameEdited = true;
            }

            if (validator is not null && result is not null)
                TextInstanceName.ApplyValidation(name, validator, result);
            else
                TextInstanceName.Validate();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "生成默认实例名称失败");
        }
        finally
        {
            if (_nameLookup == lookup)
            {
                _updatingInstanceName = false;
                _nameLookup = null;
                UpdateLocation();
            }
        }
    }

    private void RefreshInstanceNameIfNeeded()
    {
        if (_instanceNameEdited || string.IsNullOrEmpty(_vm.VersionName))
            return;
        var source = (Folder: GameFolders.mcFolderSelected,
            BaseName: _defaultNameGenerator.Generate(_vm.VersionName, _selector.Selection, null));
        if (_nameSource == source) return;
        _nameSource = source;
        _ = SetDefaultInstanceNameAsync(source.Folder, source.BaseName);
    }

    private void OnSelectionChanged()
    {
        if (_selector is null || _version is null)
            return;
        RefreshInstanceNameIfNeeded();
        RefreshLogo();
        UpdateWarnings();
        UpdateLocation();
    }

    private void UpdateWarnings()
    {
        WarningsView.SetWarnings(_selector.GetWarningFlags());
    }

    private void RefreshLogo()
    {
        if (ImgLogo is null)
            return;
        var logo = McInstallFlow.ResolveSelectionIcon(_selector.Selection, _versionIcon);
        ImgLogo.Source = logo;
        _vm.VersionIcon = logo;
    }

    private void UpdateLocation()
    {
        try
        {
            var folder = GameFolders.mcFolderSelected;
            if (string.IsNullOrEmpty(folder))
            {
                _vm.HasNoFolder = true;
                _vm.CanStartInstall = false;
                return;
            }

            _vm.HasNoFolder = false;
            var canStart = _version is not null
                && _nameLookup is null
                && TextInstanceName.ValidateRules.Count > 0
                && TextInstanceName.IsValidated;
            _vm.CanStartInstall = canStart;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "刷新安装位置失败");
        }
    }

    #endregion

    #region 安装

    private void OnInstanceNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _startingInstall || !BtnStart.IsEnabled)
            return;
        _ = StartInstallAsync();
        e.Handled = true;
    }

    private async Task StartInstallAsync()
    {
        if (_startingInstall || _nameLookup is not null)
            return;
        _startingInstall = true;
        try
        {
            if (_version is null || string.IsNullOrEmpty(_vm.VersionName))
            {
                ShowSelectStage();
                return;
            }

            if (_selector.Selection.HasAny
                && Config.Launch.IndieSolutionV2 is 0 or 2
                && !await McInstallFlow.ConfirmInstanceIsolationAsync())
                return;

            var folder = GameFolders.mcFolderSelected;
            if (string.IsNullOrEmpty(folder))
            {
                HintService.Show(Hints.Error(Lang.Text("Download.Install.NoFolder")));
                _vm.HasNoFolder = true;
                return;
            }

            var name = TextInstanceName.Text?.Trim() ?? "";
            TextInstanceName.Validate();
            if (!TextInstanceName.IsValidated)
            {
                HintService.Show(
                    Hints.Error(
                        string.IsNullOrEmpty(TextInstanceName.ValidateResult)
                            ? Lang.Text("Download.Install.NameInvalid")
                            : TextInstanceName.ValidateResult));
                return;
            }

            var instanceFolder = Path.Combine(folder, "versions", name)
                + Path.DirectorySeparatorChar;
            var instanceJsonPath = Path.Combine(instanceFolder, $"{name}.json");
            var overwrite = false;
            if (File.Exists(instanceJsonPath))
            {
                var exists = await DialogService.Instance.ShowAsync(
                    new TextDialogRequest
                    {
                        Title = Lang.Text("Minecraft.Download.Error.InstanceAlreadyExists.Title"),
                        Content = Lang.Text(
                            "Minecraft.Download.Error.InstanceAlreadyExists",
                            name,
                            Environment.NewLine),
                        Buttons = DialogButtons.OkCancel,
                        IsWarn = true
                    });
                if (!exists.IsConfirmed)
                    return;
                overwrite = true;
            }

            var request = new McInstallRequest
            {
                targetInstanceName = name,
                targetInstanceFolder = instanceFolder,
                minecraftJson = _vm.VersionUrl,
                minecraftName = _vm.VersionName
            };
            _selector.Selection.ApplyTo(request);

            var installCombo = McInstallFlow.TryStart(
                request,
                overwrite,
                () => $"{name} {Lang.Text("Common.Action.Install")}",
                instanceFolder,
                "开始安装失败",
                (loader, newState) => OnInstallFinished(loader, newState, name, instanceFolder));
            if (installCombo is null)
                return;
            ShowSelectStage();
        }
        finally
        {
            _startingInstall = false;
        }
    }

    private void OnInstallFinished(
        Loading.LoaderBase loader,
        LoadState newState,
        string instanceName,
        string instanceFolder)
    {
        // 失败或取消时回滚本次安装创建的路径；成功时清理备份
        McInstallRecovery.HandleTerminalState(loader, instanceFolder);
        if (newState == LoadState.Finished)
        {
            McInstallFlow.ApplyFinished(instanceName);
            HintService.Show(
                Hints.Success(
                    Lang.Text(
                        "Common.Status.TaskSuccess",
                        $"{instanceName} {Lang.Text("Common.Action.Install")}")));
            _versions.RefreshInstalledMarks();
            return;
        }

        HintService.Show(
            Hints.Error(
                newState == LoadState.Aborted
                    ? Lang.Text("Minecraft.Download.Error.InstallationCanceled")
                    : loader.Error?.Message
                    ?? Lang.Text("Download.Install.Error.OperationFailed")));
    }

    #endregion
}