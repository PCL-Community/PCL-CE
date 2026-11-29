using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>接收授权端点重定向回调的通道，每次授权创建一个实例。</summary>
public interface IAuthorizationCodeReceiver : IDisposable
{
    /// <summary>写入授权请求与令牌请求的 redirect_uri。</summary>
    string RedirectUri { get; }

    /// <summary>等待一次授权回调。</summary>
    Task<AuthorizationCallback> ReceiveAsync(CancellationToken token);
}

/// <summary>授权回调参数（RFC 6749 §4.1.2）。</summary>
public sealed record AuthorizationCallback(string? Code, string? State, string? Error, string? ErrorDescription)
{
    /// <summary>校验 state 与错误后返回授权码。</summary>
    /// <exception cref="IdentityModelAuthenticationException">state 不匹配、服务器返回错误或缺少授权码。</exception>
    public string GetCode(string expectedState)
    {
        if (!string.Equals(State, expectedState, StringComparison.Ordinal))
            throw new IdentityModelAuthenticationException("invalid_state", "授权回调的 state 与请求不一致。");
        if (!string.IsNullOrEmpty(Error))
            throw new IdentityModelAuthenticationException(Error, ErrorDescription);
        return string.IsNullOrEmpty(Code)
            ? throw new IdentityModelAuthenticationException("invalid_request", "授权回调缺少 code。")
            : Code;
    }
}
