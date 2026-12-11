using PCL.Views.Shell;
using PCL.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.UI.Hints;
using PCL.Core.Utils.Exts;
using PCL.Core.ViewModel;
using PCL.Navigation;
using PCL.Network;
using PCL.Views.Pages.Homepage;

namespace PCL;

/// <summary>启动页左栏的视图模型：实例状态、账号状态与启动按钮状态机。</summary>
public partial class PageLaunchLeftViewModel : ViewModelBase
{
    private readonly ILaunchPageHost _pageHost =
        PCL.Core.Platform.ApplicationRuntime.GetService<ILaunchPageHost>() ?? new LaunchPageHost();

    /// <summary>启动页左栏内嵌的登录子视图种类。</summary>
    public enum LaunchPageKind
    {
        None,
        Auth,
        Ms,
        Profile,
        ProfileSkin,
        Offline
    }

    private bool _isLoadFinished;
    private bool _logAttached;

    private LaunchButtonAction _launchButtonAction = LaunchButtonAction.Loading;

    private LaunchStage _launchStage = LaunchStage.Preflight;

    [ObservableProperty] private bool _shouldShowHint;

    [ObservableProperty] private double _showProgress;

    public PageLaunchLeftViewModel()
    {
        HiddenFeatureState.Changed += () => Dispatcher.UIThread.Post(RefreshButtonState);
    }

    [ObservableProperty] public partial bool HasLaunchDownloader { get; set; }

    [ObservableProperty] public partial bool IsInstanceButtonEnabled { get; set; }

    [ObservableProperty] public partial bool IsInstanceButtonVisible { get; set; } = true;

    [ObservableProperty] public partial bool IsLaunchButtonEnabled { get; set; }

    [ObservableProperty] public partial bool IsLaunched { get; set; }

    [ObservableProperty] public partial bool IsLaunchingProgressVisible { get; set; } = true;

    [ObservableProperty] public partial bool IsMoreButtonVisible { get; set; }

    [ObservableProperty] public partial bool IsShowingLaunching { get; set; }

    public string LaunchButtonText =>
        _launchButtonAction switch
        {
            LaunchButtonAction.Loading => Lang.Text("Launch.Home.Button.Loading"),
            LaunchButtonAction.Download => Lang.Text("Launch.Home.Button.Download"),
            _ => Lang.Text("Launch.Home.Button.Launch")
        };

    public string LaunchingDownloadText =>
        LauncherCommon.GetString(NetFacade.NetManager.Speed) + "/s";

    [ObservableProperty] public partial string LaunchingHintText { get; set; } = string.Empty;

    public string LaunchingMethodText
    {
        get
        {
            var profile = ProfileService.Current;
            return profile?.ProfileType switch
            {
                ProfileType.Offline => Lang.Text("Launch.Account.Type.Offline"),
                ProfileType.Microsoft => Lang.Text("Launch.Account.Type.Microsoft"),
                ProfileType.Authlib or ProfileType.YggdrasilConnect =>
                    Lang.Text("Launch.Account.Type.ThirdParty")
                    + (string.IsNullOrEmpty(profile.ServerName)
                        ? ""
                        : " / " + profile.ServerName),
                _ => ""
            };
        }
    }

    public string LaunchingNameText => InstanceList.McMinecraftInstanceSelected?.Name ?? "";

    public string LaunchingProgressText => Lang.Number(ShowProgress, "P2");

    public string LaunchingStageText => _launchStage switch
    {
        LaunchStage.Preflight => Lang.Text("Minecraft.Launch.Stage.Root"),
        LaunchStage.Authenticating => Lang.Text("Minecraft.Launch.Stage.Login"),
        LaunchStage.ResolvingJava => Lang.Text("Minecraft.Launch.Stage.GetJava"),
        LaunchStage.PlanningFiles or LaunchStage.DownloadingLibraries
            or LaunchStage.DownloadingAssets => Lang.Text("Minecraft.Launch.Stage.CompleteFiles"),
        LaunchStage.BuildingArguments => Lang.Text("Minecraft.Launch.Stage.GetArguments"),
        LaunchStage.ExtractingNatives => Lang.Text("Minecraft.Launch.Stage.ExtractNatives"),
        LaunchStage.PreparingEnvironment => Lang.Text("Minecraft.Launch.Stage.PreLaunch"),
        LaunchStage.RunningPreLaunch => Lang.Text("Minecraft.Launch.Stage.CustomCommand"),
        LaunchStage.StartingProcess => Lang.Text("Minecraft.Launch.Stage.StartProcess"),
        LaunchStage.WaitingForWindow => Lang.Text("Minecraft.Launch.Stage.WaitWindow"),
        LaunchStage.Completed => Lang.Text("Minecraft.Launch.Stage.End"),
        _ => Lang.Text("Common.Action.Initialize")
    };

    public string LaunchingTitleText =>
        IsShowingLaunching && ShowProgress >= 1d
            ? Lang.Text("Launch.Status.Title.Launched")
            : GameLaunchService.Resolve().Current?.Request.ExportScriptPath is null
                ? Lang.Text("Launch.Status.Title.Launching")
                : Lang.Text("Launch.Status.Title.ExportingScript");

    public string VersionNameText =>
        !_isLoadFinished
            ? Lang.Text("Launch.Home.Instance.Loading")
            : InstanceList.McMinecraftInstanceSelected is null
                ? Lang.Text("Launch.Home.Instance.NotFound")
                : InstanceList.McMinecraftInstanceSelected.Name;

    public bool IsFirstLoadStarted { get; private set; }

    /// <summary>后台实例检查完成或需要刷新登录子视图时触发，由页面转发到自身刷新逻辑。</summary>
    public event Action? RefreshPageRequested;

    partial void OnShowProgressChanged(double value)
    {
        OnPropertyChanged(nameof(LaunchingProgressText));
        RefreshLaunchingTitle();
    }

    /// <summary>首次进入启动页时加载实例与账号信息；重复调用只刷新按钮状态。</summary>
    public void InitializePage()
    {
        RefreshButtonState();
        if (IsFirstLoadStarted)
            return;
        IsFirstLoadStarted = true;

        InstanceList.mcInstanceListLoader.LoadingStateChanged += (_, _) =>
            Dispatcher.UIThread.Post(RefreshButtonState);
        GameFolders.McFolderListLoader.LoadingStateChanged += (_, _) =>
            Dispatcher.UIThread.Post(RefreshButtonState);
        LauncherState.InstanceSelectionChanged += _ =>
            Dispatcher.UIThread.Post(RefreshButtonState);

        try
        {
            ProfileService.Load();
            if (ProfileService.LastUsedProfile >= 0
                && ProfileService.LastUsedProfile < ProfileService.Profiles.Count)
                ProfileService.SelectAt(ProfileService.LastUsedProfile);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "加载登录档案失败", LauncherLogLevel.Feedback);
        }

        RefreshPageRequested?.Invoke();
        _ = Task.Run(LoadInstanceAsync);
    }

    /// <summary>在 UI 线程重新计算启动按钮与实例按钮的文案、可用性和可见性。</summary>
    public void RefreshButtonState()
    {
        int currentState;
        if (!_isLoadFinished)
            currentState = 0;
        else if (InstanceList.McMinecraftInstanceSelected is null)
            currentState = Config.Preference.Hide.PageDownload ? 1 : 2;
        else
            currentState = 3;

        var action = currentState switch
        {
            0 => LaunchButtonAction.Loading,
            1 => LaunchButtonAction.Disabled,
            2 => LaunchButtonAction.Download,
            _ => LaunchButtonAction.Launch
        };
        if (_launchButtonAction != action)
        {
            _launchButtonAction = action;
            OnPropertyChanged(nameof(LaunchButtonText));
        }

        OnPropertyChanged(nameof(VersionNameText));

        IsInstanceButtonEnabled = currentState != 0;
        IsLaunchButtonEnabled = currentState switch
        {
            0 or 1 => false,
            2 => true,
            _ => ProfileService.Current is not null && !GameLaunchService.Resolve().IsLaunching
        };
        var instanceButtonVisible =
            !Config.Preference.Hide.FunctionSelect || HiddenFeatureState.ForceShow;
        IsInstanceButtonVisible = instanceButtonVisible;
        IsMoreButtonVisible = currentState == 3 && instanceButtonVisible;
    }

    /// <summary>根据当前账号与目标登录类型决定登录子视图。</summary>
    public LaunchPageKind ResolveLoginPageKind(ProfileType? targetLoginType = null)
    {
        if (targetLoginType is { } requested)
            return requested switch
            {
                ProfileType.Microsoft => LaunchPageKind.Ms,
                ProfileType.Authlib => LaunchPageKind.Auth,
                ProfileType.Offline => LaunchPageKind.Offline,
                _ => LaunchPageKind.Profile
            };

        if (ProfileService.Current is not null)
        {
            if (_launchButtonAction == LaunchButtonAction.Launch)
                IsLaunchButtonEnabled = true;
            return LaunchPageKind.ProfileSkin;
        }

        if (_launchButtonAction != LaunchButtonAction.Download)
            IsLaunchButtonEnabled = false;
        return LaunchPageKind.Profile;
    }

    /// <summary>进入启动中界面，重置进度状态。</summary>
    public void BeginLaunching()
    {
        IsShowingLaunching = true;
        ShowProgress = 0d;
        IsLaunched = false;
        HasLaunchDownloader = false;
        ShouldShowHint = false;
        IsLaunchingProgressVisible = true;
        _launchStage = LaunchStage.Preflight;
        OnPropertyChanged(nameof(LaunchingNameText));
        OnPropertyChanged(nameof(LaunchingStageText));
        LaunchingHintText = Config.Preference.ShowLaunchingHint
            ? HomepageHints.GetRandomHint(true, true)
            : "";
        RefreshLaunchingMethod();
        RefreshLaunchingTitle();
    }

    /// <summary>退出启动中界面。</summary>
    public void EndLaunching()
    {
        IsShowingLaunching = false;
    }

    /// <summary>刷新启动进度、当前阶段、下载速度与提示状态；实际控件动画由页面根据结果执行。</summary>
    public bool RefreshLaunching(bool animationRunning)
    {
        if (!IsShowingLaunching)
            return false;
        var session = GameLaunchService.Resolve().Current;
        if (session is null || session.State == LaunchState.Cancelled)
            return false;

        try
        {
            var isLaunched = session.Stage is LaunchStage.WaitingForWindow or LaunchStage.Completed;
            if (animationRunning)
                isLaunched = false;

            if (session.Stage != _launchStage)
            {
                _launchStage = session.Stage;
                OnPropertyChanged(nameof(LaunchingStageText));
            }

            var actualProgress = session.Progress;
            if (actualProgress >= ShowProgress)
                ShowProgress += (actualProgress - ShowProgress) * 0.2d + 0.005d;
            if (actualProgress <= ShowProgress)
                ShowProgress = actualProgress;
            if (isLaunched)
                ShowProgress = 1d;

            IsLaunched = isLaunched;
            IsLaunchingProgressVisible = !isLaunched;
            HasLaunchDownloader = session.Stage is LaunchStage.DownloadingLibraries
                or LaunchStage.DownloadingAssets;
            OnPropertyChanged(nameof(LaunchingDownloadText));

            if (session.Request.CaptureLiveLog && session.Watcher is { } watcher && !_logAttached)
            {
                _logAttached = true;
                _pageHost.AttachLog(watcher);
            }

            var shouldShowHint = isLaunched && Config.Preference.ShowLaunchingHint;
            if (shouldShowHint && !ShouldShowHint)
                LaunchingHintText = HomepageHints.GetRandomHint(true, true);
            ShouldShowHint = shouldShowHint;
            return true;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Minecraft.Launch.Error.RefreshInfo"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Minecraft.Launch.Error.RefreshInfo"));
            return false;
        }
    }

    [RelayCommand]
    private void Launch()
    {
        if (GameLaunchService.Resolve().IsLaunching || !IsLaunchButtonEnabled)
            return;

        switch (_launchButtonAction)
        {
            case LaunchButtonAction.Launch:
                if (InstanceList.McMinecraftInstanceSelected is null)
                    return;
                if (File.Exists(InstanceList.McMinecraftInstanceSelected.Directory + ".pclignore"))
                {
                    HintService.Show(
                        Hints.Error(Lang.Text("Launch.Home.Instance.InstallingCannotLaunch")));
                    return;
                }

                _logAttached = false;
                var instance = InstanceList.McMinecraftInstanceSelected!;
                var session = LaunchRequestFactory.Start(instance);
                if (session is null)
                    return;
                _pageHost.ShowLaunching();
                RefreshButtonState();
                _pageHost.ClearLaunchLog();
                session.Log += (_, args) => Dispatcher.UIThread.Post(() =>
                    _pageHost.AppendLaunchLog(
                        $"\r\n[{DateTime.Now:HH:mm:ss}] {args.Message}"));
                _ = session.Completion.ContinueWith(task => Dispatcher.UIThread.Post(() =>
                {
                    var result = task.Result;
                    if (!result.Success && !result.Cancelled && result.Error is { } error)
                        HintService.Show(Hints.Error(error.Message));
                    _pageHost.ShowLogin();
                    RefreshButtonState();
                }), TaskScheduler.Default);
                break;
            case LaunchButtonAction.Download:
                _pageHost.NavigateToDownloadInstall();
                break;
            case LaunchButtonAction.Loading:
            case LaunchButtonAction.Disabled:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    [RelayCommand]
    private void SelectInstance()
    {
        if (GameLaunchService.Resolve().IsLaunching)
            return;
        _pageHost.NavigateToInstanceSelect();
    }

    [RelayCommand]
    private void OpenInstanceSettings()
    {
        if (GameLaunchService.Resolve().IsLaunching)
            return;
        var instance = InstanceList.McMinecraftInstanceSelected;
        if (instance is null)
            return;
        if (File.Exists(instance.Directory + ".pclignore"))
        {
            HintService.Show(Hints.Error(Lang.Text("Launch.Home.Instance.InstallingCannotSetup")));
            return;
        }

        _pageHost.NavigateToInstanceSetup(instance);
    }

    [RelayCommand]
    private void CancelLaunch()
    {
        var session = GameLaunchService.Resolve().Current;
        if (session is null)
            return;
        session.WriteLog("已取消启动");
        session.Cancel();
        _pageHost.ShowLogin();
    }

    private void RefreshLaunchingMethod()
    {
        OnPropertyChanged(nameof(LaunchingMethodText));
    }

    private void RefreshLaunchingTitle()
    {
        OnPropertyChanged(nameof(LaunchingTitleText));
    }

    private enum LaunchButtonAction
    {
        Loading,
        Launch,
        Download,
        Disabled
    }

    #region 实例加载

    private async Task LoadInstanceAsync()
    {
        MinecraftInstance? instance = null;
        try
        {
            // 自动整合包安装：先切换到启动器目录下的 .minecraft，再在确认文件夹后执行安装。
            var packInstallPath = ResolveAutoModpackPath();
            if (packInstallPath is not null)
                PrepareAutoModpackFolder();

            var folderPath = await ResolveMinecraftFolderAsync().ConfigureAwait(false);

            if (packInstallPath is not null)
                await InstallAutoModpackAsync(packInstallPath).ConfigureAwait(false);

            var selection = States.Game.SelectedInstance;
            if (!string.IsNullOrEmpty(selection))
            {
                var candidate = MinecraftInstanceService.FromName(selection);
                if (candidate.Directory.StartsWithF(folderPath) && candidate.Check())
                    instance = candidate;
            }

            if (instance is null)
            {
                LoadInstanceList(folderPath);
                instance = PickFirstUsableInstance();
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "加载 Minecraft 实例失败", LauncherLogLevel.Feedback);
        }

        LauncherCommon.RunInUi(() =>
        {
            InstanceList.McMinecraftInstanceSelected = instance;
            States.Game.SelectedInstance = instance?.Name ?? "";
            _isLoadFinished = true;
            RefreshButtonState();
            RefreshPageRequested?.Invoke();
        });
    }

    private static string? ResolveAutoModpackPath()
    {
        var executableDirectory = LauncherPaths.UserDataRoot;
        var zipPath = Path.Combine(executableDirectory, "modpack.zip");
        var mrpackPath = Path.Combine(executableDirectory, "modpack.mrpack");
        string? installPath = null;
        if (File.Exists(zipPath))
            installPath = zipPath;
        if (File.Exists(mrpackPath))
            installPath = mrpackPath;
        if (installPath is not null && !RestrictedFeatures.Check("auto-modpack-install"))
            installPath = null;
        return installPath;
    }

    private static void PrepareAutoModpackFolder()
    {
        var separator = Path.DirectorySeparatorChar;
        var folder = LauncherPaths.DefaultMinecraftDirectory + separator;
        States.Game.SelectedFolder = "$.minecraft" + separator;
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(Path.Combine(folder, "versions"));
            GameFolders.McFolderLauncherProfilesJsonCreate(folder);
        }

        var displayName = GetFolderDisplayName(folder);
        var folders = (States.Game.Folders ?? "")
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        if (!folders.Any(entry => entry.EndsWith(">" + folder, StringComparison.OrdinalIgnoreCase)))
            folders.Add($"{displayName}>{folder}");
        States.Game.Folders = string.Join("|", folders);
        GameFolders.mcFolderSelected = folder;
    }

    private static string GetFolderDisplayName(string folder)
    {
        var separator = Path.DirectorySeparatorChar;
        var trimmed = folder.TrimEnd(separator);
        var name = Path.GetFileName(trimmed) ?? "";
        if (name == ".minecraft")
            name = Path.GetFileName(Path.GetDirectoryName(trimmed) ?? "") ?? "";
        if (string.IsNullOrWhiteSpace(name))
            name = "Minecraft";
        return name.Length > 40 ? name[..39] : name;
    }

    private static async Task InstallAutoModpackAsync(string installPath)
    {
        try
        {
            LauncherCommon.Log("[Launch] 需自动安装整合包：" + installPath);
            var installLoader = Modpack.ModpackInstall(installPath);
            await installLoader.WaitForExitAsync().ConfigureAwait(false);
            if (installLoader.State == LoadState.Finished && File.Exists(installPath))
            {
                LauncherCommon.Log("[Launch] 自动安装整合包成功，清理安装包：" + installPath);
                File.Delete(installPath);
            }
        }
        catch (Exception ex) when (ex is CancelledException or OperationCanceledException)
        {
            LauncherCommon.Log(ex, "自动安装整合包被用户取消：" + installPath);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Folder.Error.InstallPack", installPath),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Select.Folder.Error.InstallPack", installPath));
        }
    }

    private static async Task<string> ResolveMinecraftFolderAsync()
    {
        if (GameFolders.McFolderListLoader.State is LoadState.Waiting or LoadState.Failed)
            GameFolders.McFolderListLoader.Start(null, true);
        await GameFolders.McFolderListLoader.WaitForExitAsync().ConfigureAwait(false);

        var selected = States.Game.SelectedFolder;
        var folderPath = string.IsNullOrEmpty(selected)
            ? ""
            : selected.Replace("$", LauncherPaths.UserDataRoot);
        if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
        {
            GameFolders.mcFolderSelected = folderPath;
            return folderPath;
        }

        LauncherCommon.Log(
            string.IsNullOrEmpty(folderPath)
                ? "[Launch] 没有已储存的 Minecraft 文件夹"
                : "[Launch] Minecraft 文件夹无效，该文件夹已不存在：" + folderPath,
            LauncherLogLevel.Debug);
        GameFolders.McFolderListLoader.Start(null, true);
        await GameFolders.McFolderListLoader.WaitForExitAsync().ConfigureAwait(false);
        if (GameFolders.mcFolderList.Count == 0)
            return "";

        folderPath = GameFolders.mcFolderList[0].Location;
        States.Game.SelectedFolder = folderPath.Replace(LauncherPaths.UserDataRoot, "$");
        GameFolders.mcFolderSelected = folderPath;
        return folderPath;
    }

    private static void LoadInstanceList(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath))
            return;
        Loading.LoaderFolderRun(
            InstanceList.mcInstanceListLoader,
            folderPath,
            Loading.LoaderFolderRunType.ForceRun,
            1,
            "versions" + Path.DirectorySeparatorChar,
            true);
    }

    private static MinecraftInstance? PickFirstUsableInstance()
    {
        var first = InstanceList.Instances.FirstOrDefault();
        return first is null
               || InstancePresentationService.Describe(first).Logo.Contains("RedstoneBlock")
            ? null
            : first;
    }

    #endregion
}