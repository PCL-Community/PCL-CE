using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Essentials;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Platform;

namespace PCL.Core.Updates;

/// <summary>更新提示条的严重级别。</summary>
public enum UpdateHintSeverity
{
    Info = 0,
    Success = 1,
    Error = 2
}

/// <summary>更新流程向 UI 层发出的交互桥接契约。</summary>
public interface IUpdateUi
{
    int ShowMessageBox(
        string caption,
        string? title = null,
        string? button1 = null,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        Action? button1Action = null,
        Action? button2Action = null,
        Action? button3Action = null);

    Task<bool> ShowAnnouncementDialogAsync(ApiV3AnnouncementItem announcement);

    Task<string?> ShowStartupAnnouncementsAsync(IReadOnlyList<ApiV3AnnouncementItem> unread);

    void ShowHint(string text, UpdateHintSeverity severity = UpdateHintSeverity.Info);

    void NavigateSetupUpdate();

    void ShowUpdateRestartButton(string tooltipKey, params object?[] args);

    void RefreshDownloadButton();

    void UpdateSetupButton(string textKey, bool enabled, params object?[] args);

    void ExitApplication(bool restart);
}

public static class UpdateUi
{
    public static IUpdateUi? Current => ApplicationRuntime.GetService<IUpdateUi>();
}

/// <summary>启动器统一更新与公告门面（基于 APIv3）： 供页面、启动流程、退出流程、反馈与崩溃分析模块统一调用。</summary>
public static class UpdateManager
{
    private static readonly Lazy<ApiV3Client> _LazyClient = new(() => new ApiV3Client());

    private static readonly Lazy<UpdateEngine> _LazyEngine =
        new(() => new UpdateEngine(_LazyClient.Value));

    private static readonly Lazy<AnnouncementManager> _LazyAnnouncements =
        new(() => new AnnouncementManager(_LazyClient.Value));

    private static readonly Lazy<LobbyStatusService> _LazyLobbyStatus =
        new(() => new LobbyStatusService(_LazyClient.Value));

    private static int _startupCheckStarted;

    public static ApiV3Client Client => _LazyClient.Value;

    public static UpdateEngine Engine => _LazyEngine.Value;

    public static AnnouncementManager Announcements => _LazyAnnouncements.Value;

    public static LobbyStatusService LobbyStatus => _LazyLobbyStatus.Value;

    public static UpdateTarget Target => Engine.Target;

    public static UpdateSnapshot Snapshot => Engine.Snapshot;

    public static bool SupportsInAppUpdate => Target.SupportsInAppSelfUpdate;

    public static LauncherAutoUpdateBehavior EffectiveUpdateMode =>
        Target.ResolveUpdateMode(Config.Update.UpdateMode);

    public static bool IsUpdateWaitingRestart => Engine.Snapshot.IsReadyToInstall;

    public static bool IsDownloading =>
        Engine.Snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying;

    public static bool IsCurrentVersionBeta =>
        ApiV3Options.InstalledChannel(Basics.VersionName) == UpdateChannel.Beta;

    public static Task CancelNativeUpdateAsync()
    {
        return _LazyEngine.IsValueCreated
            ? _LazyEngine.Value.StopNativeAsync()
            : Task.CompletedTask;
    }

    public static event EventHandler<UpdateSnapshot>? SnapshotChanged
    {
        add => Engine.SnapshotChanged += value;
        remove => Engine.SnapshotChanged -= value;
    }

    /// <summary>启动后后台执行：检查更新（遵守用户自动更新策略）并异步展示未读 APIv3 公告。</summary>
    public static void StartBackgroundChecks()
    {
        if (Interlocked.Exchange(ref _startupCheckStarted, 1) != 0)
            return;

        _ = Task.Run(async () =>
        {
            UpdateService.CleanupCompletedUpdates(Path.Combine(Paths.Temp, "Update"));
            await Task
                .WhenAll(_RunAutoUpdateAsync(), _RunStartupAnnouncementsAsync())
                .ConfigureAwait(false);
        });
    }

    public static Task<UpdateSnapshot> CheckForUpdateAsync(
        UpdateChannel? channelOverride = null,
        CancellationToken cancellationToken = default)
    {
        return Engine.CheckForUpdateAsync(channelOverride, cancellationToken);
    }

    public static async Task<UpdateSnapshot> DownloadAndStageAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = await Engine.DownloadAndStageAsync(cancellationToken).ConfigureAwait(false);
        if (snapshot.IsReadyToInstall && snapshot.Release is { } release)
            UpdateUi.Current?.ShowUpdateRestartButton(
                "Main.Extra.UpdateRestart.ToolTipWithVersion",
                Basics.VersionName,
                release.VersionName);

        return snapshot;
    }

    public static Task<UpdateVersionStatus> GetVersionStatusAsync(
        CancellationToken cancellationToken = default)
    {
        return Engine.GetVersionStatusAsync(cancellationToken);
    }

    public static UpdateVersionStatus GetVersionStatus()
    {
        try
        {
            return GetVersionStatusAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "同步获取版本状态失败");
            return UpdateVersionStatus.Unknown;
        }
    }

    /// <summary>启动暂存更新器并在需要时关闭当前启动器进程。</summary>
    public static async Task ApplyPendingUpdateAndExitAsync(
        bool restartAfterUpdate,
        bool exitCurrentApp = true)
    {
        if (!IsUpdateWaitingRestart && !(exitCurrentApp && Snapshot.CanRetryInstall))
            return;

        try
        {
            using var confirmation =
                new CancellationTokenSource(TimeSpan.FromSeconds(exitCurrentApp ? 15 : 4));
            if (!await Engine.LaunchStagedUpdaterAsync(restartAfterUpdate, confirmation.Token))
            {
                if (exitCurrentApp)
                    UpdateUi.Current?.ShowHint(
                        Snapshot.Stage switch
                        {
                            UpdateStage.Unsupported => Lang.Text(
                                "Setup.Update.StatusText.Unsupported"),
                            UpdateStage.ReadOnlyLocation => Lang.Text(
                                "Setup.Update.StatusText.ReadOnly"),
                            UpdateStage.InvalidStaging => Lang.Text(
                                "Setup.Update.StatusText.InvalidStaging"),
                            _ => Lang.Text("Setup.Update.StatusText.RecheckBeforeInstall")
                        });
                return;
            }

            if (exitCurrentApp)
                UpdateUi.Current?.ExitApplication(false);
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Update", "启动更新替换进程失败");
            if (exitCurrentApp)
                UpdateUi.Current?.ShowHint(
                    Lang.Text("Setup.Update.Hint.ConfirmOnline"),
                    UpdateHintSeverity.Error);
        }
    }

    private static async Task _RunStartupAnnouncementsAsync()
    {
        try
        {
            var unread = await Announcements.FetchUnreadAnnouncementsAsync().ConfigureAwait(false);
            if (unread.Count == 0 || UpdateUi.Current is not { } ui)
                return;

            var shownId = await ui.ShowStartupAnnouncementsAsync(unread).ConfigureAwait(false);
            if (shownId is not null)
                AnnouncementManager.MarkAsShown([shownId]);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "ApiV3", "展示启动器公告失败");
        }
    }

    private static async Task _RunAutoUpdateAsync()
    {
        try
        {
            var behavior = EffectiveUpdateMode;
            if (behavior == LauncherAutoUpdateBehavior.Disable)
                return;

            var snapshot = await CheckForUpdateAsync(ApiV3Options.SelectedChannel)
                .ConfigureAwait(false);
            if (snapshot is { Stage: UpdateStage.ReadyToInstall, Release: { } alreadyReady })
            {
                UpdateUi.Current?.ShowUpdateRestartButton(
                    "Main.Extra.UpdateRestart.ToolTipWithVersion",
                    Basics.VersionName,
                    alreadyReady.VersionName);
                return;
            }

            if (snapshot.Stage is UpdateStage.InvalidStaging or UpdateStage.InstallFailed)
            {
                UpdateUi.Current?.ShowHint(
                    snapshot.Stage == UpdateStage.InvalidStaging
                        ? Lang.Text("Setup.Update.StatusText.InvalidStaging")
                        : Lang.Text("Setup.Update.StatusText.InstallFailed"),
                    UpdateHintSeverity.Error);
                return;
            }

            if (snapshot.Stage == UpdateStage.ReadOnlyLocation)
            {
                UpdateUi.Current?.ShowHint(
                    Target.InstallMode == UpdateInstallMode.MacAppBundle
                        ? Lang.Text("Setup.Update.StatusText.Mac.Move")
                        : Lang.Text("Setup.Update.StatusText.ReadOnly"));
                return;
            }

            if (snapshot is
                {
                    Stage: UpdateStage.PackageManagerUpdateAvailable or UpdateStage.ManualInstall,
                    Release: { } externalRelease
                })
            {
                if (snapshot.IsStale
                    || snapshot is { Stage: UpdateStage.ManualInstall, ManualInstaller: null }
                    || snapshot.RepositoryStatus is { MayDowngrade: true }
                        or { Action: RepositoryAction.Current or RepositoryAction.Unavailable })
                    return;

                if (snapshot.RepositoryStatus?.Action == RepositoryAction.Restart)
                    UpdateUi.Current?.ShowHint(
                        Lang.Text("Update.RestartRequired", externalRelease.VersionName));
                else
                    _ShowUpdatePrompt(externalRelease.VersionName);
                return;
            }

            if (snapshot.Stage != UpdateStage.UpdateAvailable
                || snapshot.Release is not { } release)
                return;

            if (behavior == LauncherAutoUpdateBehavior.AnnounceOnly)
            {
                _ShowUpdatePrompt(release.VersionName);
                return;
            }

            var downloaded = await DownloadAndStageAsync().ConfigureAwait(false);
            if (!downloaded.IsReadyToInstall)
                return;

            if (behavior == LauncherAutoUpdateBehavior.DownloadAndAnnounce)
                UpdateUi.Current?.ShowHint(
                    Lang.Text("Update.RestartRequired", release.VersionName),
                    UpdateHintSeverity.Success);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "自动检查或下载 APIv3 更新失败");
        }
    }

    private static void _ShowUpdatePrompt(string versionName)
    {
        if (UpdateUi.Current is not { } ui)
            return;

        var result = ui.ShowMessageBox(
            Lang.Text("Update.Available", Basics.VersionName, versionName),
            Lang.Text("Update.Title"),
            Lang.Text("Update.Action"),
            Lang.Text("Update.Later"));
        if (result == 1)
            ui.NavigateSetupUpdate();
    }
}