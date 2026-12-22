using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Minecraft.IdentityModel.OAuth;

namespace PCL.Core.Minecraft.IdentityModel.Extensions.Pkce;

/// <summary>
/// 带 PKCE（S256）支持的客户端 <br/>
/// 授权地址与授权码兑换之间保存 code_verifier，非线程安全，请勿在多个线程间共享实例
/// </summary>
public class PkceClient(OAuthClientOptions options) : IOAuthClient
{
    private readonly SimpleOAuthClient _client = new(options);
    private PkceCodePair? _pkce;

    public string GetAuthorizeUrl(string[] scopes, string state, Dictionary<string, string>? extData)
    {
        _pkce = PkceCodePair.Create();
        extData = new Dictionary<string, string>(extData ?? [])
        {
            ["code_challenge"] = _pkce.Challenge,
            ["code_challenge_method"] = PkceCodePair.Method
        };
        return _client.GetAuthorizeUrl(scopes, state, extData);
    }

    /// <exception cref="InvalidOperationException">尚未调用 <see cref="GetAuthorizeUrl" />。</exception>
    public Task<AuthorizeResult?> AuthorizeWithCodeAsync(string code, CancellationToken token, Dictionary<string, string>? extData = null)
    {
        var pkce = _pkce ?? throw new InvalidOperationException("Challenge code is invalid");
        _pkce = null;
        extData = new Dictionary<string, string>(extData ?? []) { ["code_verifier"] = pkce.Verifier };
        return _client.AuthorizeWithCodeAsync(code, token, extData);
    }

    public Task<DeviceCodeData?> GetCodePairAsync(string[] scopes, CancellationToken token, Dictionary<string, string>? extData = null)
        => _client.GetCodePairAsync(scopes, token, extData);

    public Task<AuthorizeResult?> AuthorizeWithDeviceAsync(DeviceCodeData data, CancellationToken token, Dictionary<string, string>? extData = null)
        => _client.AuthorizeWithDeviceAsync(data, token, extData);

    public Task<AuthorizeResult?> AuthorizeWithSilentAsync(AuthorizeResult data, CancellationToken token, Dictionary<string, string>? extData = null)
        => _client.AuthorizeWithSilentAsync(data, token, extData);
}
