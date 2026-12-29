using PCL.Core.App.IoC;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.IdentityModel.OAuth;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Threading;

namespace PCL.Core.UI.Profile;

/// <summary>在系统浏览器打开授权页，并显示等待弹窗。</summary>
public sealed class BrowserAuthorizationPromptService : IAuthorizationPrompt
{
    public async Task ShowAsync(Uri authorizationUri, CancellationToken token)
    {
        var url = authorizationUri.AbsoluteUri;
        ApplicationRuntime.Current.Platform.Shell.OpenUrl(url);

        await DialogService
            .Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Launch.Account.LoginDialog.MinecraftLogin"),
                    Content = Lang.Text("Launch.Account.LoginDialog.BrowserInstructions"),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(
                            Lang.Text("Launch.Account.LoginDialog.ReopenWebpage"),
                            () => ApplicationRuntime.Current.Platform.Shell.OpenUrl(url)),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel")))
                },
                token)
            .ConfigureAwait(false);

        UiDispatcher.Post(static () =>
        {
            var window = Lifecycle.CurrentApplication?.MainWindow;
            if (window is null)
                return;
            if (window.IsMinimized)
                window.Restore();
            window.Activate();
        });
    }
}