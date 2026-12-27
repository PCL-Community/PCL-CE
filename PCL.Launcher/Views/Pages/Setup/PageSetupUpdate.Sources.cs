// SPDX-License-Identifier: Apache-2.0

using Avalonia.Threading;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Hints;
using PCL.Core.Updates;

namespace PCL.Views.Pages.Setup;

public partial class PageSetupUpdate
{
    private void InitializeUpdateSources()
    {
        SaveMirrorChyanKey.Click += (_, _) => ChangeKey(MirrorChyanKey.Text ?? string.Empty);
        ClearMirrorChyanKey.Click += (_, _) => ChangeKey(string.Empty);
        MirrorChyanKey.TextChanged += (_, _) =>
            SaveMirrorChyanKey.IsEnabled = !string.IsNullOrWhiteSpace(MirrorChyanKey.Text);
        Announcements.ShouldLoad = () => !CardAnnouncements.IsSwapped;
        CardAnnouncements.Swap += (_, _) =>
        {
            if (!CardAnnouncements.IsSwapped) Announcements.Reload();
        };
        Loaded += (_, _) =>
        {
            UpdateArtifactDownloader.MirrorChyanStatusChanged += RefreshUpdateSources;
            LocalizationService.LanguageChanged += RefreshUpdateSources;
            RefreshUpdateSources();
        };
        Unloaded += (_, _) =>
        {
            UpdateArtifactDownloader.MirrorChyanStatusChanged -= RefreshUpdateSources;
            LocalizationService.LanguageChanged -= RefreshUpdateSources;
            MirrorChyanKey.Text = string.Empty;
        };
    }

    private void ChangeKey(string key)
    {
        if (UpdateArtifactDownloader.SetMirrorChyanKey(key))
            MirrorChyanKey.Text = string.Empty;
        else
            HintService.Show(Hints.Error(Lang.Text("Setup.Error.OperationFailed")));
    }

    private void RefreshUpdateSources()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshUpdateSources);
            return;
        }

        CardMirrorChyan.IsVisible = UpdateManager.Target.Platform == "windows";
        if (!CardMirrorChyan.IsVisible) return;

        var enabled = !string.IsNullOrWhiteSpace(Config.Update.MirrorChyanKey);

        SaveMirrorChyanKey.IsEnabled = !string.IsNullOrWhiteSpace(MirrorChyanKey.Text);
        ClearMirrorChyanKey.IsVisible = enabled;

        MirrorChyanKey.HintText = Lang.Text(
            enabled
                ? "Setup.Update.MirrorChyan.Replace"
                : "Setup.Update.MirrorChyan.Input");

        MirrorChyanStatus.Text =
            (ApiV3Options.SelectedChannel, UpdateArtifactDownloader.MirrorChyanStatus) switch
            {
                (UpdateChannel.Nightly, _)
                    => Lang.Text("Setup.Update.MirrorChyan.Nightly"),
                (_, MirrorChyanState.Invalid)
                    => Lang.Text("Setup.Update.MirrorChyan.Invalid"),
                (_, MirrorChyanState.Expired)
                    => Lang.Text("Setup.Update.MirrorChyan.Expired"),
                (_, MirrorChyanState.QuotaExceeded)
                    => Lang.Text("Setup.Update.MirrorChyan.Quota"),
                (_, MirrorChyanState.NotAvailable)
                    => Lang.Text("Setup.Update.MirrorChyan.Unavailable"),
                _
                    => Lang.Text(
                        enabled
                            ? "Setup.Update.MirrorChyan.Enabled"
                            : "Setup.Update.MirrorChyan.Disabled")
            };
    }
}