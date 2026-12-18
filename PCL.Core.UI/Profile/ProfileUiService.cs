using System.Runtime.ExceptionServices;
using System.Text.Json;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.IdentityModel.OAuth;
using PCL.Core.Minecraft.Profile.Authentication;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.Utils;

namespace PCL.Core.UI.Profile;

/// <summary>登录档案相关的界面交互。</summary>
public interface IProfileUi
{
    Task<AuthorizeResult?> ShowDeviceCodeLoginAsync(
        DeviceCodeAuthenticationContext context,
        CancellationToken token);

    bool HandleMicrosoftXstsError(IdentityModelAuthenticationException exception);
    bool HandleMicrosoftNotOwnedError(IdentityModelAuthenticationException exception);
    bool HandleMicrosoftCreateProfileError(IdentityModelAuthenticationException exception);
}

public static class ProfileUi
{
    public static IProfileUi? Current => ApplicationRuntime.GetService<IProfileUi>();

    public static IAuthorizationPrompt? AuthorizationPrompt =>
        ApplicationRuntime.GetService<IAuthorizationPrompt>();

    public static AuthenticationRequest CreateMicrosoftLoginRequest(MicrosoftLoginMethod method)
    {
        return method == MicrosoftLoginMethod.DeviceCode
            ? new AuthenticationRequest
            {
                DeviceCodeHandler = ShowDeviceCodeLoginAsync
            }
            : new AuthenticationRequest
            {
                AuthorizationPrompt = AuthorizationPrompt
            };
    }

    public static Task<AuthorizeResult?> ShowDeviceCodeLoginAsync(
        DeviceCodeAuthenticationContext context,
        CancellationToken token)
    {
        return Current?.ShowDeviceCodeLoginAsync(context, token)
            ?? Task.FromResult<AuthorizeResult?>(null);
    }

    public static bool HandleMicrosoftXstsError(IdentityModelAuthenticationException ex)
    {
        return Current?.HandleMicrosoftXstsError(ex) ?? false;
    }

    public static bool HandleMicrosoftNotOwnedError(IdentityModelAuthenticationException ex)
    {
        return Current?.HandleMicrosoftNotOwnedError(ex) ?? false;
    }

    public static bool HandleMicrosoftCreateProfileError(IdentityModelAuthenticationException ex)
    {
        return Current?.HandleMicrosoftCreateProfileError(ex) ?? false;
    }
}

/// <summary>基于 DialogService 的登录档案交互实现。</summary>
public sealed class ProfileUiService : IProfileUi
{
    public async Task<AuthorizeResult?> ShowDeviceCodeLoginAsync(
        DeviceCodeAuthenticationContext context,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        AuthorizeResult? authorization = null;
        Exception? error = null;
        var request = new LoginDialogRequest
        {
            Title = Lang.Text("Launch.Account.LoginDialog.MinecraftLogin"),
            Buttons = default,
            Data = JsonSerializer
                .SerializeToNode(context.Data, JsonCompat.SerializerOptions)!
                .AsObject(),
            DeviceCodePoll = async (_, pollToken) =>
            {
                using var linked =
                    CancellationTokenSource.CreateLinkedTokenSource(token, pollToken);
                return await context.PollAsync(linked.Token).ConfigureAwait(false);
            },
            LoginResultHandler = (oauth, _) =>
            {
                authorization = oauth;
                return Task.CompletedTask;
            },
            CompletionHandler = result => error = result as Exception
        };

        var dialog = await DialogService.Instance.ShowAsync(request, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (error is not null)
            ExceptionDispatchInfo.Throw(error);
        return !dialog.IsConfirmed
            ? throw new OperationCanceledException("用户取消了登录。")
            : authorization;
    }

    public bool HandleMicrosoftXstsError(IdentityModelAuthenticationException exception)
    {
        if (exception.Error is not { } error
            || !error.StartsWith("xsts_", StringComparison.OrdinalIgnoreCase))
            return false;

        switch (error.AsSpan(5))
        {
            case "2148916227":
                Show(
                    Lang.Text("Minecraft.Launch.Login.Microsoft.Banned"),
                    Lang.Text("Minecraft.Launch.Login.Failed"),
                    "Minecraft.Launch.Login.IKnow",
                    true);
                return true;

            case "2148916233":
                if (Confirm(
                        Lang.Text("Minecraft.Launch.Login.Microsoft.XboxNotRegistered"),
                        Lang.Text("Minecraft.Launch.Login.Hint"),
                        Lang.Text("Minecraft.Launch.Login.Register")))
                    OpenUrl("https://signup.live.com/signup");
                return true;

            case "2148916235":
                Show(
                    Lang.Text("Minecraft.Launch.Login.Microsoft.RegionBlocked"),
                    Lang.Text("Minecraft.Launch.Login.Failed"),
                    "Minecraft.Launch.Login.IKnow",
                    false);
                return true;

            case "2148916238":
                OpenUrl(
                    Confirm(
                        Lang.Text("Minecraft.Launch.Login.Microsoft.Underage.Message"),
                        Lang.Text("Minecraft.Launch.Login.Hint"),
                        Lang.Text("Minecraft.Launch.Login.Microsoft.Underage.AgeOver13"))
                        ? "https://account.live.com/editprof.aspx"
                        : "https://support.microsoft.com/zh-cn/account-billing");
                return true;

            default:
                return false;
        }
    }

    public bool HandleMicrosoftNotOwnedError(IdentityModelAuthenticationException exception)
    {
        return _HandleMicrosoftPromptError(
            exception,
            "minecraft_not_owned",
            "Minecraft.Launch.Login.Microsoft.NotPurchased",
            "Minecraft.Launch.Login.Microsoft.PurchaseMinecraft",
            "https://www.xbox.com/zh-cn/games/store/minecraft-java-bedrock-edition-for-pc/9nxp44l49shj");
    }

    public bool HandleMicrosoftCreateProfileError(IdentityModelAuthenticationException exception)
    {
        return _HandleMicrosoftPromptError(
            exception,
            "profile_not_created",
            "Minecraft.Launch.Login.Microsoft.CreateProfile.Message",
            "Minecraft.Launch.Login.Microsoft.CreateProfile.Button",
            "https://www.minecraft.net/zh-hans/msaprofile/mygames/editprofile");
    }

    private static bool _HandleMicrosoftPromptError(
        IdentityModelAuthenticationException exception,
        string expectedError,
        string messageKey,
        string confirmKey,
        string url)
    {
        if (!string.Equals(exception.Error, expectedError, StringComparison.OrdinalIgnoreCase))
            return false;

        if (Confirm(
                Lang.Text(messageKey),
                Lang.Text("Minecraft.Launch.Login.Failed"),
                Lang.Text(confirmKey)))
            OpenUrl(url);

        return true;
    }

    private static bool Confirm(string content, string title, string confirmText)
    {
        return DialogService.Instance.ShowBlockingOnWorkerThread(
                    new TextDialogRequest
                    {
                        Title = title,
                        Content = content,
                        Buttons = DialogButtons.From(
                            DialogButton.Create(confirmText),
                            DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                        IsWarn = true
                    })
                .Button
            == 1;
    }

    private static void Show(
        string content,
        string title,
        string buttonKey,
        bool isWarn)
    {
        _ = DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = title,
                Content = content,
                Buttons = DialogButtons.From(DialogButton.Create(Lang.Text(buttonKey))),
                IsWarn = isWarn
            });
    }

    private static void OpenUrl(string url)
    {
        ApplicationRuntime.Current.Platform.Shell.OpenUrl(url);
    }
}