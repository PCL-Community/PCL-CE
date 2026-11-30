using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>刷新令牌许可（RFC 6749 §6）：无需用户交互，服务器未轮换刷新令牌时沿用原值。</summary>
public sealed class RefreshTokenCommand(IOAuthClient client, string refreshToken, string[] scopes) : IOAuthTokenCommand
{
    public async Task<AuthorizeResult> ExecuteAsync(CancellationToken token)
    {
        var result = await client.AuthorizeWithSilentAsync(
            new AuthorizeResult { RefreshToken = refreshToken },
            token,
            new Dictionary<string, string> { ["scope"] = string.Join(' ', scopes) }).ConfigureAwait(false);
        var success = result.EnsureSuccess();
        return success with { RefreshToken = success.RefreshToken ?? refreshToken };
    }
}
