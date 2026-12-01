using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Updates;

namespace PCL.Core.UI.Updates;

public static class UpdateScheduler
{
    public static async Task StartBackgroundCheckAsync()
    {
        try
        {
            var announcementTask = Task.Run(LoadAnnouncements);

            var backend = UpdateManager.Backend;
            var policy = UpdateManager.Policy;
            if (backend is null || policy is null)
            {
                _ = announcementTask;
                return;
            }

            if (backend.Snapshot.IsReadyToInstall)
            {
                ShowRestartButton(backend);
                return;
            }

            var mode = Config.Update.UpdateMode;
            if (mode == LauncherAutoUpdateBehavior.Disable) return;

            var snapshot = await backend.CheckAsync().ConfigureAwait(false);
            if (snapshot.Stage != UpdateStage.UpdateAvailable
                || snapshot.Version is null)
                return;

            if (policy.Capability == UpdateCapability.Manual
                || policy.Capability == UpdateCapability.PackageManager)
            {
                ShowUpdateMessage(snapshot.Version.Name);
                return;
            }

            switch (mode)
            {
                case LauncherAutoUpdateBehavior.AnnounceOnly:
                    ShowUpdateMessage(snapshot.Version.Name);
                    break;

                case LauncherAutoUpdateBehavior.DownloadAndAnnounce:
                    await backend.StartUpdateAsync().ConfigureAwait(false);
                    if (backend.Snapshot.IsReadyToInstall)
                        ShowRestartButton(backend);
                    break;

                case LauncherAutoUpdateBehavior.DownloadAndInstall:
                    await backend.StartUpdateAsync().ConfigureAwait(false);
                    break;
            }

            _ = announcementTask;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "后台检查更新失败");
        }
    }

    private static void ShowRestartButton(UpdateBackend backend)
    {
        UpdateUi.Current?.ShowUpdateRestartButton(
            "Main.Extra.UpdateRestart.ToolTipWithVersion",
            Basics.VersionName,
            backend.Snapshot.Version?.Name ?? string.Empty);
    }

    private static void ShowUpdateMessage(string version)
    {
        var result = UpdateUi.Current?.ShowMessageBox(
                Lang.Text("Update.Available", Basics.VersionName, version),
                Lang.Text("Update.Title"),
                Lang.Text("Update.Action"),
                Lang.Text("Common.Action.Cancel"))
            ?? 0;

        if (result == 1)
            UpdateUi.Current?.NavigateSetupUpdate();
    }

    private static void LoadAnnouncements()
    {
        try
        {
            if (States.System.AnnounceSolution > 1)
                return;

            var showed = States
                .ShowedAnnouncements
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .ToList();
            var announcements = UpdateSources
                .GetAnnouncementList()
                .Content
                .Where(item => !showed.Contains(item.Id))
                .ToList();

            LogWrapper.Info("Update", $"需要展示的公告数量：{announcements.Count}");
            if (announcements.Count == 0)
                return;

            Basics.RunInNewThread(
                () =>
                {
                    foreach (var item in announcements)
                        UpdateUi.Current?.ShowMessageBox(
                            item.Detail,
                            item.Title,
                            item.Btn1 is null ? string.Empty : item.Btn1.Text,
                            item.Btn2 is null ? string.Empty : item.Btn2.Text,
                            Lang.Text("Common.Action.Close"),
                            button1Action: () =>
                            {
                                if (item.Btn1 is not null)
                                    AnnouncementActions.Current?.Execute(
                                        item.Btn1.Command,
                                        item.Btn1.CommandParameter);
                            },
                            button2Action: () =>
                            {
                                if (item.Btn2 is not null)
                                    AnnouncementActions.Current?.Execute(
                                        item.Btn2.Command,
                                        item.Btn2.CommandParameter);
                            });
                },
                "Announcement");

            showed.AddRange(announcements.Select(item => item.Id));
            States.ShowedAnnouncements = string.Join("|", showed.Distinct());
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "加载更新公告失败");
        }
    }
}