using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.App.Media;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.UI.Background;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Game;
using PCL.Core.Updates;
using PCL.Core.Utils.OS;
using PCL.Navigation;
using PCL.UI;
using PCL.UI.Controls;
using PlainToolkit.ObjectiveC.Runtime;

namespace PCL.Views.Shell;

public sealed class StartupEffects(
    Window window,
    TitleBar titleBar,
    BackgroundLayer background,
    ExtraButtonsPanel extraButtons)
{
    private const string WindowAnimationKey = "Startup Window Show";
    private const int WindowWarmUpTimeoutMilliseconds = 1000;
    private Action? _finishWindowAnimation;
    private bool _hasRun;

    private static double WindowTargetOpacity =>
        Math.Clamp(Config.Preference.Theme.WindowOpacity / 1000d + 0.4d, 0.4d, 1d);

    public void Run()
    {
        if (_hasRun) return;
        _hasRun = true;

        try
        {
            UiLogBridge.Install();
            GameWatcherUiService.ShutdownButtonRefreshRequested +=
                extraButtons.RefreshShutdownButton;
            GameFolders.ApplySelectedFolder(States.Game.SelectedFolder);
            LauncherCommon.ModeDebug = Config.Debug.Enabled;
            ApplyLockWindowSize();
            titleBar.RefreshTitleAppearance();
            background.Refresh();
            extraButtons.RefreshAllStates();
            RegisterConfigObservers();
            WarmupLoaders();
            MediaService.Current?.RefreshMusic(false, true);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "应用启动界面设置失败");
        }

        try
        {
            PageRouter.Navigate(MainTab.Launch);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "初始化启动页失败");
        }

        _ = ShowWindowAsync();
        Basics.RunInNewThread(ShowStartupDialogs, "StartupDialogs");
    }

    private void ApplyWindowOpacity()
    {
        if (OperatingSystem.IsMacOS()
            && window.TryGetPlatformHandle()?.Handle is { } handle
            && handle != 0)
        {
            window.Opacity = 1d;
            new ObjCObject(handle).SendMessage(
                ObjCSel.FromString("setAlphaValue:"),
                WindowTargetOpacity);
            return;
        }

        window.Opacity = WindowTargetOpacity;
    }

    internal void FinishWindowAnimation()
    {
        if (_finishWindowAnimation is not { } finish) return;
        AnimationService.CancelAnimationByName(WindowAnimationKey);
        finish();
    }

    private async Task ShowWindowAsync()
    {
        var root = window.Content as Control;
        TransformGroup? transform = null;
        _finishWindowAnimation = Finish;
        try
        {
            root?.Opacity = 1d;
            if (OperatingSystem.IsWindows() && root is not null)
                root.CacheMode ??= new BitmapCache();
            if (root is null
                || AnimationService.IsInstant
                || PlatformStartup.Shell.UsesNativeWindowAnimation)
            {
                Finish();
                return;
            }

            root.RenderTransformOrigin = RelativePoint.TopLeft;
            var rotate = new RotateTransform(-4d);
            var translate = new TranslateTransform(0d, 60d);
            transform = new TransformGroup();
            transform.Children.Add(rotate);
            transform.Children.Add(translate);
            root.RenderTransform = transform;
            if (OperatingSystem.IsWindows())
            {
                // 保留实时位图缓存供进场和退场复用；零 alpha 会被剔除，预绘制使用最低非零 alpha。
                window.Opacity = 1d / 255d;
                await Dispatcher.UIThread.AwaitWithPriority(
                    WarmUpWindowAsync(root),
                    DispatcherPriority.Loaded);
            }

            if (_finishWindowAnimation is null) return;
            if (!window.IsVisible
                || window.WindowState == WindowState.Minimized
                || !ReferenceEquals(root.RenderTransform, transform))
            {
                Finish();
                return;
            }

            window.IsHitTestVisible = true;
            AnimationService.Run(
                new List<IAnimation>
                {
                    new OpacityAnimation(window, WindowTargetOpacity - window.Opacity, 250),
                    new DoubleAnimation(
                        value => translate.Y += value,
                        -translate.Y,
                        600,
                        ease: new BackEaseWithPowerOut(EasePower.Weak)),
                    new DoubleAnimation(
                        value => rotate.Angle += value,
                        -rotate.Angle,
                        500,
                        ease: new BackEaseWithPowerOut(EasePower.Weak)),
                    new ActionAnimation(
                        () =>
                        {
                            Finish();
                            LogWrapper.Debug("UI", "窗口进场动画完成");
                        },
                        true)
                },
                WindowAnimationKey);
        }
        catch (Exception ex)
        {
            if (_finishWindowAnimation is null) return;
            Finish();
            LogWrapper.Warn(ex, "UI", "窗口进场动画失败，直接显示窗口");
        }

        return;

        void Finish()
        {
            _finishWindowAnimation = null;
            if (root is not null)
                if (transform is not null)
                {
                    if (!ReferenceEquals(root.RenderTransform, transform)) return;
                    root.RenderTransform = null;
                }

            ApplyWindowOpacity();
            window.IsHitTestVisible = true;
        }
    }

    private static async Task WarmUpWindowAsync(Control root)
    {
        using var timeout = new CancellationTokenSource(WindowWarmUpTimeoutMilliseconds);
        try
        {
            for (var frame = 0; frame < 2; frame++)
            {
                var batch = await Dispatcher.UIThread.InvokeAsync(
                    () =>
                    {
                        root.InvalidateVisual();
                        return ElementComposition
                            .GetElementVisual(root)
                            ?.Compositor.RequestCompositionBatchCommitAsync();
                    },
                    DispatcherPriority.Loaded,
                    timeout.Token);
                if (batch is null) return;
                await Dispatcher.UIThread.AwaitWithPriority(
                    batch.Rendered.WaitAsync(timeout.Token),
                    DispatcherPriority.Loaded);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            // 预热仅用于降低后续动画的首次绘制开销，超时不应被当作渲染或动画失败。
            LogWrapper.Debug("UI", "窗口进场动画预热超时，跳过剩余预热并继续播放动画");
        }
    }

    private void ApplyLockWindowSize()
    {
        window.CanResize = !Config.Preference.LockWindowSize;
    }

    private void RegisterConfigObservers()
    {
        States.Game.SelectedFolderConfig.Observe(
            new ConfigObserver(
                ConfigEvent.Changed,
                e => GameFolders.ApplySelectedFolder(e.Value as string)));
        Config.Preference.Theme.WindowOpacityConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => ApplyWindowOpacity()));
        Config.Debug.EnabledConfig.Observe(
            new ConfigObserver(
                ConfigEvent.Update,
                e => LauncherCommon.ModeDebug = e.NewValue is true));
        Config.Preference.LockWindowSizeConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => ApplyLockWindowSize()));
        ConfigService
            .GetConfigItem<string>("UiFont")
            .Observe(
                new ConfigObserver(ConfigEvent.Update, _ => LaunchFonts.InstallGlobalFont()));
        Config.Preference.WindowTitleTypeConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => titleBar.RefreshTitleAppearance()));
        Config.Preference.WindowTitleCustomTextConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => titleBar.RefreshTitleAppearance()));
        Config.Preference.TopBarLeftAlignConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => titleBar.RefreshTitleAppearance()));

        Config.Preference.Background.BackgroundColorfulConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => background.RefreshColor()));
        Config.Preference.Background.WallpaperOpacityConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => background.ApplyPresentation()));
        Config.Preference.Background.WallpaperSuitModeConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => background.ApplyPresentation()));
        Config.Preference.Background.WallpaperBlurRadiusConfig.Observe(
            new ConfigObserver(ConfigEvent.Update, _ => background.ApplyPresentation()));
    }

    private static void WarmupLoaders()
    {
        try
        {
            GameDownload.dlClientListMojangLoader.Start(1);
            States.System.StartupCount += 1;
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "初始化加载池失败");
        }

        try
        {
            var lastVersion = States.System.LastVersion;
            if (lastVersion != Basics.VersionCode)
            {
                LogWrapper.Info("UI", $"版本号从 {lastVersion} 变更为 {Basics.VersionCode}");
                States.System.LastVersion = Basics.VersionCode;
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "记录版本号失败");
        }
    }

    private static async void ShowStartupDialogs()
    {
        try
        {
            ShowSpecialVersionHint();
            await ShowEnvironmentWarningAsync();
            await ShowEulaDialogAsync();
            if (!States.System.LauncherEula) return;
            if (await UseExistingDataAsync()) return;
            await ShowTelemetryDialogAsync();
            UpdateManager.StartBackgroundChecks();
            HardwareInfo.GetHardwareInfo();
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "启动弹窗提示失败");
        }
    }

    private static async Task<bool> UseExistingDataAsync()
    {
        if (Paths.ExistingDataDirectory is not { } existing) return false;

        var result = await DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Main.ExistingData.Title"),
                Content = Lang.Text("Main.ExistingData.Message", existing, Paths.Data),
                Buttons = DialogButtons.Create("Main.ExistingData.Use", "Main.ExistingData.Keep")
            });
        if (!result.IsConfirmed) return false;

        try
        {
            Paths.SelectExistingData();
            UiInteraction.RunOnUi(UiInteraction.Restart);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWrapper.Warn(ex, "UI", "无法保存启动器数据目录选择");
            await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Main.ExistingData.FailedTitle"),
                    Content = Lang.Text("Main.ExistingData.Failed", Paths.Data),
                    Buttons = DialogButtons.Ok
                });
            return false;
        }
    }

    private static void ShowSpecialVersionHint()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("PCL_DISABLE_DEBUG_HINT") is not null) return;
        DialogService.Instance.ShowNotification(
            new TextDialogRequest
            {
                Title = Lang.Text("Main.SpecialVersion.Title"),
                Content = Lang.Text("Main.SpecialVersion.DebugHint")
                    + Environment.NewLine
                    + Environment.NewLine
                    + Lang.Text("Main.SpecialVersion.HideHintNotice"),
                Buttons = DialogButtons.From(
                    DialogButton.Create(Lang.Text("Main.SpecialVersion.IUnderstand")),
                    DialogButton.Create(
                        Lang.Text("Main.SpecialVersion.OpenDownloadPageAndExit"),
                        () =>
                        {
                            OpenWebsite("https://github.com/PCL-Community/PCL-CE/releases/latest");
                            UiInteraction.Shutdown();
                        })),
                IsWarn = true
            });
#endif
    }

    private static async Task ShowEnvironmentWarningAsync()
    {
        try
        {
            var service = ApplicationRuntime.GetService<IRuntimeEnvironmentService>()
                ?? throw new InvalidOperationException("运行环境检查服务尚未初始化");
            var issues = service.GetIssues(Basics.ExecutablePath);
            if (issues.Count == 0) return;
            LogWrapper.Info("UI", $"启动环境检查发现问题：{string.Join(", ", issues)}");

            var problems = issues.Select(issue => Lang.Text(
                issue switch
                {
                    RuntimeEnvironmentIssue.OutdatedSystem when OperatingSystem.IsWindows() =>
                        "Application.EnvironmentWarning.WindowsVersion",
                    RuntimeEnvironmentIssue.OutdatedSystem when OperatingSystem.IsMacOS() =>
                        "Application.EnvironmentWarning.MacOsVersion",
                    RuntimeEnvironmentIssue.System32Bit =>
                        "Application.EnvironmentWarning.System32Bit",
                    RuntimeEnvironmentIssue.TempFolder =>
                        "Application.EnvironmentWarning.TempFolder",
                    RuntimeEnvironmentIssue.SocialSoftwareFolder =>
                        "Application.EnvironmentWarning.SocialSoftwareFolder",
                    _ => throw new ArgumentOutOfRangeException(nameof(issue), issue, null)
                }));

            await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Application.EnvironmentWarning.Title"),
                    Content = Lang.Text(
                        "Application.EnvironmentWarning.Message",
                        string.Join(Environment.NewLine, problems)),
                    Buttons = DialogButtons.Create("Application.EnvironmentWarning.IKnow"),
                    IsWarn = true
                });
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", "启动环境检查失败");
        }
    }

    private static async Task ShowEulaDialogAsync()
    {
        if (States.System.LauncherEula) return;

        var button = (await DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Main.Eula.Title"),
                Content = Lang.Text("Main.Eula.Message"),
                Buttons = DialogButtons.From(
                    DialogButton.Create(Lang.Text("Common.Action.Agree")),
                    DialogButton.Create(Lang.Text("Common.Action.Decline")),
                    DialogButton.Create(
                        Lang.Text("Main.Eula.View"),
                        () => OpenWebsite("https://shimo.im/docs/rGrd8pY8xWkt6ryW")))
            })).Button;

        switch (button)
        {
            case 1:
                States.System.LauncherEula = true;
                break;
            case 2:
                UiInteraction.Shutdown();
                break;
        }
    }

    private static async Task ShowTelemetryDialogAsync()
    {
        if (!Config.System.TelemetryConfig.IsDefault()) return;

        var button = (await DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Main.Telemetry.Title"),
                Content = Lang.Text("Main.Telemetry.Message"),
                Buttons = DialogButtons.AgreeDecline
            })).Button;
        Config.System.TelemetryConfig.SetValue(button == 1, forceNewValue: true);
    }

    private static void OpenWebsite(string url)
    {
        try
        {
            Process.Start(
                new ProcessStartInfo(url)
                {
                    UseShellExecute = true
                });
        }
        catch (Exception ex)
        {
            LogWrapper.Warn("UI", $"打开网页失败：{ex.Message}");
        }
    }
}