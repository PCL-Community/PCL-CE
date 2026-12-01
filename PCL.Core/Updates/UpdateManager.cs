using System;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;

namespace PCL.Core.Updates;

public static class UpdateManager
{
    public enum VersionStatus
    {
        Latest,
        NotLatest,
        Unknown
    }

    private static readonly UpdateSnapshot _IdleSnapshot = new(UpdateStage.Idle);

    public static UpdateBackend? Backend { get; private set; }
    public static UpdatePolicy? Policy { get; private set; }

    public static UpdateSnapshot Snapshot => Backend?.Snapshot ?? _IdleSnapshot;
    public static bool IsUpdateWaitingRestart => Snapshot.IsReadyToInstall;
    public static bool SupportsInAppUpdate => Policy?.SupportsInAppUpdate ?? false;

    private static ReleaseChannel EffectiveChannel
    {
        get
        {
            var build = Basics.VersionName;
            var buildChannel = build.Contains("-nightly", StringComparison.OrdinalIgnoreCase)
                ? ReleaseChannel.Nightly
                : build.Contains("-beta", StringComparison.OrdinalIgnoreCase)
                    ? ReleaseChannel.Beta
                    : ReleaseChannel.Release;
            var configured = (ReleaseChannel)Config.Update.UpdateChannel;
            var channel = (ReleaseChannel)Math.Max((int)configured, (int)buildChannel);
            if (channel == ReleaseChannel.Nightly)
            {
                // TODO: APIv3 Nightly 源接入后移除回退。
                LogWrapper.Warn("Update", "Nightly 更新源尚未接入，暂按 Beta 处理");
                channel = ReleaseChannel.Beta;
            }

            return channel;
        }
    }

    public static void Configure(UpdateBackend backend, UpdatePolicy policy)
    {
        Backend = backend;
        Policy = policy;
    }

    public static UpdateBackend CreateBackend(UpdateTarget target)
    {
        return new UpdateBackend(
            target,
            UpdateSources.Create(target),
            new FileUpdateStateStore(),
            EffectiveChannel);
    }

    public static async Task UpdateRestartAsync(bool restart)
    {
        if (Backend is null)
            return;

        var result = await Backend.ApplyAsync(restart).ConfigureAwait(false);
        if (result.ShouldExit)
            UpdateUi.Current?.ExitApplication(false);
        else if (!string.IsNullOrWhiteSpace(result.Error))
            UpdateUi.Current?.ShowHint(result.Error, UpdateHintKind.Error);
    }

    public static void UpdateRestart(bool triggerRestartAndByEnd, bool triggerRestart = true)
    {
        try
        {
            if (Backend is null)
                return;

            var result = Backend.ApplyAsync(triggerRestart).GetAwaiter().GetResult();
            if (triggerRestartAndByEnd && result.ShouldExit)
                UpdateUi.Current?.ExitApplication(false);
            else if (!string.IsNullOrWhiteSpace(result.Error))
                UpdateUi.Current?.ShowHint(result.Error, UpdateHintKind.Error);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Update", "启动更新程序失败");
            UpdateUi.Current?.ShowHint(
                Lang.Text("Update.Error.UpdateBlockedMessage", Basics.ExecutableDirectory),
                UpdateHintKind.Error);
        }
    }

    public static VersionStatus GetVersionStatus()
    {
        return Snapshot.Stage switch
        {
            UpdateStage.UpToDate => VersionStatus.Latest,
            UpdateStage.UpdateAvailable
                or UpdateStage.ReadyToInstall
                or UpdateStage.Downloading
                or UpdateStage.Verifying
                => VersionStatus.NotLatest,
            _ => VersionStatus.Unknown
        };
    }
}