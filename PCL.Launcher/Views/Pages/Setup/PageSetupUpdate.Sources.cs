// SPDX-License-Identifier: Apache-2.0

using Avalonia.Threading;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.Updates;

namespace PCL.Views.Pages.Setup;

public partial class PageSetupUpdate
{
    private void InitializeUpdateSources()
    {
        EditMirrorChyanKey.Click += (_, _) =>
        {
            MirrorChyanEditor.IsVisible = true;
            RefreshUpdateSources();
            MirrorChyanKey.Focus();
        };
        CancelMirrorChyanKey.Click += (_, _) => CloseMirrorEditor();
        SaveMirrorChyanKey.Click += (_, _) => ChangeKey(MirrorChyanKey.Text ?? string.Empty);
        ClearMirrorChyanKey.Click += async (_, _) =>
        {
            var answer = await ViewModel.Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Setup.Update.MirrorChyan.RemoveTitle"),
                    Content = Lang.Text("Setup.Update.MirrorChyan.RemoveMessage"),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Common.Action.Delete")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                    IsWarn = true
                });
            if (answer.Button == 1) ChangeKey(string.Empty);
        };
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
            MirrorChyanEditor.IsVisible = false;
        };
    }

    private void CloseMirrorEditor()
    {
        MirrorChyanEditor.IsVisible = false;
        MirrorChyanKey.Text = string.Empty;
        RefreshUpdateSources();
    }

    private void ChangeKey(string key)
    {
        if (UpdateArtifactDownloader.SetMirrorChyanKey(key))
            CloseMirrorEditor();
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

        CardMirrorChyan.IsVisible = UpdateManager.Target.SupportsMirrorChyan;
        if (!CardMirrorChyan.IsVisible) return;

        var enabled = !string.IsNullOrWhiteSpace(Config.Update.MirrorChyanKey);

        SaveMirrorChyanKey.IsEnabled = !string.IsNullOrWhiteSpace(MirrorChyanKey.Text);
        ClearMirrorChyanKey.IsVisible = enabled;

        MirrorChyanActions.IsVisible = !MirrorChyanEditor.IsVisible;
        EditMirrorChyanKey.Text = enabled
            ? Lang.Text("Setup.Update.MirrorChyan.Replace")
            : Lang.Text("Setup.Update.MirrorChyan.Add");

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
