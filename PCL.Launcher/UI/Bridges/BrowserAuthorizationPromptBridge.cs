using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.IdentityModel.OAuth;
using PCL.Core.UI.Dialogs;

namespace PCL.UI.Bridges;

/// <summary>在系统浏览器打开授权页，并显示「重新打开网页 / 取消」的等待弹窗；结束后把主窗口置前。</summary>
public sealed class BrowserAuthorizationPromptBridge : IAuthorizationPrompt
{
    public async Task ShowAsync(Uri authorizationUri, CancellationToken token)
    {
        var url = authorizationUri.AbsoluteUri;
        UiInteraction.OpenWebsite(url);
        await DialogService.Instance.ShowAsync(new TextDialogRequest
        {
            Title = Lang.Text("Launch.Account.LoginDialog.MinecraftLogin"),
            Content = Lang.Text("Launch.Account.LoginDialog.BrowserInstructions"),
            Buttons = DialogButtons.From(
                DialogButton.Create(Lang.Text("Launch.Account.LoginDialog.ReopenWebpage"), () => UiInteraction.OpenWebsite(url)),
                DialogButton.Create(Lang.Text("Common.Action.Cancel")))
        }, token).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (UiInteraction.MainWindow is not { } window) return;
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        });
    }
}
