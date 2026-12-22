using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>一次 OAuth 授权许可（grant）的命令对象：封装获取令牌所需的全部参数，由调用方统一执行。</summary>
public interface IOAuthTokenCommand
{
    /// <summary>执行授权并返回成功的令牌响应。</summary>
    /// <exception cref="IdentityModelAuthenticationException">授权服务器返回错误。</exception>
    Task<AuthorizeResult> ExecuteAsync(CancellationToken token);
}
