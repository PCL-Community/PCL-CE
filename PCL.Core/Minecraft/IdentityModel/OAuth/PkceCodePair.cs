using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>RFC 7636 PKCE 校验码对，固定使用 S256 变换。</summary>
/// <param name="Verifier">code_verifier，令牌请求时提交。</param>
/// <param name="Challenge">code_challenge = BASE64URL(SHA256(ASCII(code_verifier)))，授权请求时提交。</param>
public sealed record PkceCodePair(string Verifier, string Challenge)
{
    public const string Method = "S256";

    /// <summary>以 32 字节随机数生成 43 字符的 code_verifier。</summary>
    public static PkceCodePair Create() => FromVerifier(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)));

    public static PkceCodePair FromVerifier(string verifier) =>
        new(verifier, Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
}
