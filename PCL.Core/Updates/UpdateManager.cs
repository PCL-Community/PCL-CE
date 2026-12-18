using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;
using PCL.Core.App;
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

    Task ShowAnnouncementDialogAsync(ApiV3AnnouncementItem announcement);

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

    public static bool IsUpdateWaitingRestart => Engine.Snapshot.IsReadyToInstall;

    public static bool IsDownloading =>
        Engine.Snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying;

    public static bool IsCurrentVersionBeta
    {
        get
        {
#if BETA
            return true;
#else
            return Config.Update.UpdateChannel == UpdateChannel.Beta;
#endif
        }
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
            await _RunStartupAnnouncementsAsync().ConfigureAwait(false);
            await _RunAutoUpdateAsync().ConfigureAwait(false);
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
                "Main.Extra.UpdateRestart.ToolTip.Version",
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
    public static void ApplyPendingUpdateAndExit(
        bool restartAfterUpdate,
        bool exitCurrentApp = true)
    {
        if (!IsUpdateWaitingRestart)
            return;

        try
        {
            if (!Engine.LaunchStagedUpdater(restartAfterUpdate))
            {
                UpdateUi.Current?.ShowHint(
                    Lang.Text("Update.Error.FileNotFound"),
                    UpdateHintSeverity.Error);
                return;
            }

            if (exitCurrentApp)
                UpdateUi.Current?.ExitApplication(false);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Update", "启动更新替换进程失败");
            UpdateUi.Current?.ShowHint(
                Lang.Text("Update.Error.OperationFailed"),
                UpdateHintSeverity.Error);
        }
    }

    private static async Task _RunStartupAnnouncementsAsync()
    {
        try
        {
            var unread = await Announcements.FetchUnreadAnnouncementsAsync().ConfigureAwait(false);
            if (unread.Count == 0)
                return;

            var shownIds = new List<string>(unread.Count);
            foreach (var item in unread)
                if (UpdateUi.Current is { } ui)
                {
                    await ui.ShowAnnouncementDialogAsync(item).ConfigureAwait(false);
                    shownIds.Add(item.Id);
                }

            if (shownIds.Count > 0)
                AnnouncementManager.MarkAsShown(shownIds);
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
            var behavior = Config.Update.UpdateMode;
            if (behavior == LauncherAutoUpdateBehavior.Disable)
                return;

            var snapshot = await CheckForUpdateAsync(Config.Update.UpdateChannel)
                .ConfigureAwait(false);
            if (snapshot.Stage == UpdateStage.ReadyToInstall
                && snapshot.Release is { } alreadyReady)
            {
                UpdateUi.Current?.ShowUpdateRestartButton(
                    "Main.Extra.UpdateRestart.ToolTip.Version",
                    alreadyReady.VersionName);
                return;
            }

            if (snapshot.Stage == UpdateStage.PackageManagerUpdateAvailable
                && snapshot.Release is { } pkgRelease)
            {
                UpdateUi.Current?.ShowHint(
                    Lang.Text("Update.Available", Basics.VersionName, pkgRelease.VersionName));
                return;
            }

            if (snapshot.Stage != UpdateStage.UpdateAvailable
                || snapshot.Release is not { } release)
                return;

            if (behavior == LauncherAutoUpdateBehavior.AnnounceOnly)
            {
                if (UpdateUi.Current?.ShowMessageBox(
                        Lang.Text("Update.Available", Basics.VersionName, release.VersionName),
                        Lang.Text("Update.Action"),
                        Lang.Text("Update.Action"),
                        Lang.Text("Common.Action.Cancel"))
                    == 1)
                    UpdateUi.Current?.NavigateSetupUpdate();

                return;
            }

            var downloaded = await DownloadAndStageAsync().ConfigureAwait(false);
            if (!downloaded.IsReadyToInstall)
                return;

            if (behavior == LauncherAutoUpdateBehavior.DownloadAndAnnounce)
                UpdateUi.Current?.ShowHint(
                    Lang.Text("Setup.Update.RestartInstall"),
                    UpdateHintSeverity.Success);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "自动检查或下载 APIv3 更新失败");
        }
    }
}