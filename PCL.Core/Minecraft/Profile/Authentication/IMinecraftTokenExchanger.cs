using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Minecraft.IdentityModel.OAuth;

namespace PCL.Core.Minecraft.Profile.Authentication;

/// <summary>把 Microsoft OAuth 令牌兑换为 Minecraft 档案与访问令牌。</summary>
public interface IMinecraftTokenExchanger
{
    Task<AuthenticationResult> ExchangeAsync(AuthorizeResult microsoftToken, CancellationToken token);
}
