using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>授权码 + PKCE 许可（RFC 6749 §4.1、RFC 7636）：经外部浏览器授权，再以回调中的授权码兑换令牌。</summary>
/// <param name="client">授权与令牌端点客户端。</param>
/// <param name="receiverFactory">为本次授权创建回调通道。</param>
/// <param name="prompt">引导用户完成浏览器授权的界面。</param>
/// <param name="scopes">申请的权限范围。</param>
public sealed class AuthorizationCodeCommand(
    IOAuthClient client,
    Func<IAuthorizationCodeReceiver> receiverFactory,
    IAuthorizationPrompt prompt,
    string[] scopes) : IOAuthTokenCommand
{
    public async Task<AuthorizeResult> ExecuteAsync(CancellationToken token)
    {
        using var receiver = receiverFactory();
        var pkce = PkceCodePair.Create();
        var state = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
        var authorizeUri = new Uri(client.GetAuthorizeUrl(scopes, state, new Dictionary<string, string>
        {
            ["redirect_uri"] = receiver.RedirectUri,
            ["code_challenge"] = pkce.Challenge,
            ["code_challenge_method"] = PkceCodePair.Method,
            ["prompt"] = "select_account"
        }));

        var callback = await _WaitForCallbackAsync(receiver, authorizeUri, token).ConfigureAwait(false);
        var result = await client.AuthorizeWithCodeAsync(callback.GetCode(state), token, new Dictionary<string, string>
        {
            ["redirect_uri"] = receiver.RedirectUri,
            ["code_verifier"] = pkce.Verifier
        }).ConfigureAwait(false);
        return result.EnsureSuccess();
    }

    /// <summary>回调到达或用户取消，先发生者结束等待，另一方随之取消。</summary>
    private async Task<AuthorizationCallback> _WaitForCallbackAsync(
        IAuthorizationCodeReceiver receiver, Uri authorizeUri, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            var callback = receiver.ReceiveAsync(linked.Token);
            var dismissed = prompt.ShowAsync(authorizeUri, linked.Token);
            if (await Task.WhenAny(callback, dismissed).ConfigureAwait(false) == callback)
                return await callback.ConfigureAwait(false);

            await dismissed.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            throw new OperationCanceledException("用户取消了登录。");
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
        }
    }
}
