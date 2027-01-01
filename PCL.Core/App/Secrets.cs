using PCL.Core.Utils.Exts;
using PCL.Core.Utils.OS;

namespace PCL.Core.App;

// ReSharper disable InconsistentNaming
public static class Secrets
{
    /// <summary>
    /// 微软 OAuth 的 Client ID
    /// </summary>
    public static string MSOAuthClientId { get; } = EnvironmentInterop.GetSecret("MS_CLIENT_ID", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// CurseForge API 的 Client ID
    /// </summary>
    public static string CurseForgeAPIKey { get; } = EnvironmentInterop.GetSecret("CURSEFORGE_API_KEY", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// 遥测密钥
    /// </summary>
    public static string TelemetryKey { get; } = EnvironmentInterop.GetSecret("TELEMETRY_KEY", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// Natayark ID OAuth 的 Client ID
    /// </summary>
    public static string NatayarkClientId { get; } = EnvironmentInterop.GetSecret("NAID_CLIENT_ID", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// Natayark ID OAuth 的 Client ID
    /// </summary>
    public static string NatayarkClientSecret { get; } = EnvironmentInterop.GetSecret("NAID_CLIENT_SECRET", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// 联机根服务器
    /// </summary>
    public static string[] LinkServers { get; } = EnvironmentInterop.GetSecret("LINK_SERVER_ROOT", readEnvDebugOnly: true).ReplaceNullOrEmpty().Split("|");

    /// <summary>
    /// 当前版本的 Git 提交 SHA
    /// </summary>
    public static string CommitHash { get; } = EnvironmentInterop.GetSecret("GITHUB_SHA", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// APIv3 service endpoint. Empty values fall back to the public endpoint.
    /// </summary>
    public static string ApiV3BaseUrl { get; } = EnvironmentInterop.GetSecret("PCL_APIV3_BASE_URL", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// APIv3 organization slug.
    /// </summary>
    public static string ApiV3Org { get; } = EnvironmentInterop.GetSecret("PCL_APIV3_ORG", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// APIv3 project slug.
    /// </summary>
    public static string ApiV3Project { get; } = EnvironmentInterop.GetSecret("PCL_APIV3_PROJECT", readEnvDebugOnly: true).ReplaceNullOrEmpty();

    /// <summary>
    /// Optional APIv3 trust-store override. The embedded trust store is used by default.
    /// </summary>
    public static string ApiV3TrustStoreJson { get; } = EnvironmentInterop.GetSecret("PCL_APIV3_TRUST_STORE", readEnvDebugOnly: true).ReplaceNullOrEmpty();
}
