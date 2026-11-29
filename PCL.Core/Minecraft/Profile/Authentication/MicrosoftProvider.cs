using System;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO.Net;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.IdentityModel.OAuth;
using PCL.Core.Minecraft.Profile.Authentication.Utils;
using PCL.Core.Minecraft.Profile.Models;

namespace PCL.Core.Minecraft.Profile.Authentication;

/// <summary>
/// Microsoft 消费者账号认证：按请求选择授权命令（刷新令牌、授权码 + PKCE 或设备代码）获取 OAuth 令牌，
/// 再交由 <see cref="IMinecraftTokenExchanger" /> 兑换为 Minecraft 档案。
/// </summary>
public sealed class MicrosoftProvider(
    IOAuthClient client,
    Func<IAuthorizationCodeReceiver> receiverFactory,
    IMinecraftTokenExchanger exchanger) : IAuthenticateProvider
{
    private const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    private static readonly string[] _Scopes = ["XboxLive.signin", "offline_access"];

    /// <summary>使用内置 Client ID、回环回调与 Xbox 兑换链组装默认实例。</summary>
    /// <exception cref="InvalidOperationException">未配置 MS_CLIENT_ID。</exception>
    public static MicrosoftProvider Create()
    {
        var clientId = Secrets.MSOAuthClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("Microsoft OAuth client id is not configured.");
        return new MicrosoftProvider(
            new SimpleOAuthClient(new OAuthClientOptions
            {
                ClientId = clientId,
                Meta = new EndpointMeta
                {
                    AuthorizeEndpoint = Authority + "authorize",
                    DeviceEndpoint = Authority + "devicecode",
                    TokenEndpoint = Authority + "token"
                },
                RedirectUri = string.Empty, // 由每次授权的回调通道提供
                GetClient = () => NetworkService.GetClient(NetworkService.MicrosoftEntraId)
            }),
            () => new LoopbackAuthorizationCodeReceiver(Lang.Text("Launch.Account.LoginDialog.BrowserCompleted")),
            new XboxMinecraftTokenExchanger());
    }

    public async Task<AuthenticationResult> AuthenticateAsync(AuthenticationRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var oauth = await _CreateCommand(request).ExecuteAsync(token).ConfigureAwait(false);
        return await exchanger.ExchangeAsync(oauth, token).ConfigureAwait(false);
    }

    public Task<AuthenticationResult> RefreshAsync(McProfile profile, CancellationToken token) =>
        string.IsNullOrWhiteSpace(profile.RefreshToken)
            ? throw new IdentityModelAuthenticationException("invalid_grant", "Microsoft refresh token is empty.")
            : AuthenticateAsync(new AuthenticationRequest { RefreshToken = profile.RefreshToken }, token);

    public async Task<bool> ValidateAsync(McProfile profile, CancellationToken token) =>
        !profile.IsExpired && !string.IsNullOrWhiteSpace(profile.AccessToken)
        && await MojangUtils.CheckLicenseAsync(profile, token).ConfigureAwait(false);

    /// <summary>有刷新令牌时静默刷新，否则按调用方提供的交互界面选择授权代码流或设备代码流。</summary>
    private IOAuthTokenCommand _CreateCommand(AuthenticationRequest request) => request switch
    {
        { RefreshToken: { Length: > 0 } refreshToken } => new RefreshTokenCommand(client, refreshToken, _Scopes),
        { AuthorizationPrompt: { } prompt } => new AuthorizationCodeCommand(client, receiverFactory, prompt, _Scopes),
        { DeviceCodeHandler: { } handler } => new DeviceCodeCommand(client, handler, _Scopes),
        _ => throw new IdentityModelConfigurationException(
            "Microsoft login requires a refresh token, an authorization prompt or a device code handler.")
    };
}
