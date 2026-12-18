using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Profile.Authentication;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.UI.Profile;

namespace PCL.Core.UI.Game.Launch;

/// <summary>把核心启动交互映射到 Avalonia 弹窗与提示。</summary>
public sealed class LaunchInteractionService : ILaunchInteraction
{
    public async Task<NonAsciiPathDecision> ConfirmNonAsciiPathAsync(
        string instanceName,
        CancellationToken cancellationToken)
    {
        var result = await DialogService
            .Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Minecraft.Launch.Precheck.NonAsciiPath.Title"),
                    Content = Lang.Text(
                        "Minecraft.Launch.Precheck.NonAsciiPath.Message",
                        instanceName),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(
                            Lang.Text("Minecraft.Launch.Precheck.NonAsciiPath.Continue")),
                        DialogButton.Create(
                            Lang.Text("Common.Hint.DoNotShowAgain")),
                        DialogButton.Create(
                            Lang.Text("Minecraft.Launch.Precheck.NonAsciiPath.Back"))),
                    IsWarn = true
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.Button switch
        {
            1 => NonAsciiPathDecision.Continue,
            2 => NonAsciiPathDecision.ContinueAndRemember,
            _ => NonAsciiPathDecision.Abort
        };
    }

    public async Task<bool> ConfirmJavaDownloadAsync(
        string javaVersion,
        CancellationToken cancellationToken)
    {
        var result = await DialogService
            .Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Minecraft.Launch.Java.AutoDownload.Title"),
                    Content = Lang.Text("Minecraft.Launch.Java.AutoDownload.Message", javaVersion),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Minecraft.Launch.Java.AutoDownload.Action")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel")))
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.Button == 1;
    }

    public AuthenticationRequest CreateMicrosoftLoginRequest()
    {
        return ProfileUi.CreateMicrosoftLoginRequest(Config.Launch.MsLoginMethod);
    }

    public bool HandleMicrosoftAuthenticationError(IdentityModelAuthenticationException exception)
    {
        return ProfileUi.HandleMicrosoftXstsError(exception)
            || ProfileUi.HandleMicrosoftNotOwnedError(exception)
            || ProfileUi.HandleMicrosoftCreateProfileError(exception);
    }

    public async Task<bool> ConfirmMicrosoftRefreshFailureAsync(
        Exception error,
        CancellationToken cancellationToken)
    {
        var result = await DialogService
            .Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Minecraft.Launch.Login.RefreshAccountFailed.Title"),
                    Content = Lang.Text("Minecraft.Launch.Login.RefreshAccountFailed.Message"),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Minecraft.Launch.Login.Continue")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                    IsWarn = true
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.Button == 1;
    }

    public async Task<int?> SelectProfileAsync(
        IReadOnlyList<string> candidates,
        CancellationToken cancellationToken)
    {
        var result = await DialogService
            .Instance.ShowAsync(
                new SelectDialogRequest
                {
                    Title = Lang.Text("Minecraft.Launch.Login.Auth.SelectProfile"),
                    Options =
                    [
                        .. candidates.Select(name => new DialogOption
                        {
                            Text = name
                        })
                    ],
                    Buttons = DialogButtons.OkCancel
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.IsConfirmed ? result.SelectedIndex : null;
    }

    public void ShowHint(string message, LaunchHintKind kind)
    {
        HintService.Show(
            new HintRequest
            {
                Message = message,
                Kind = kind switch
                {
                    LaunchHintKind.Success => HintKind.Success,
                    LaunchHintKind.Warning => HintKind.Warning,
                    LaunchHintKind.Error => HintKind.Error,
                    _ => HintKind.Info
                }
            });
    }

    public void OpenUrl(string url)
    {
        ApplicationRuntime.Current.Platform.Shell.OpenUrl(url);
    }
}