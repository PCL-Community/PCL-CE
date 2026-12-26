using System;
using PCL.Core.App;

namespace PCL.Core.ApiV3;

/// <summary>APIv3 服务端点与项目标识配置。</summary>
public sealed record ApiV3Options(
    string BaseUrl,
    string Organization,
    string Project)
{
    public const string DefaultBaseUrl = "https://api.pclc.cc";
    public const string DefaultOrganization = "pcl-community";
    public const string DefaultProject = "pcl-ce";

    /// <summary>当前生效的 APIv3 配置（优先使用编译期注入值，Debug 下允许环境变量覆盖）。</summary>
    public static ApiV3Options Default { get; } = LoadDefault();

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BaseUrl)
        && !string.IsNullOrWhiteSpace(Organization)
        && !string.IsNullOrWhiteSpace(Project);

    public string NormalizedBaseUrl => BaseUrl.Trim().TrimEnd('/');

    /// <summary>构造带 /v3/{org}/{project} 前缀的完整端点 URI。</summary>
    public Uri BuildProjectUri(string relativePath)
    {
        var path = relativePath.TrimStart('/');
        var baseUrl = NormalizedBaseUrl;
        var prefix = baseUrl.EndsWith("/v3", StringComparison.OrdinalIgnoreCase)
            ? $"{baseUrl}/{Uri.EscapeDataString(Organization)}/{Uri.EscapeDataString(Project)}"
            : $"{baseUrl}/v3/{Uri.EscapeDataString(Organization)}/{Uri.EscapeDataString(Project)}";
        return new Uri($"{prefix}/{path}", UriKind.Absolute);
    }

    internal Uri? ResolveSignatureUri(string pathOrUrl)
    {
        var baseUri = new Uri(NormalizedBaseUrl + "/", UriKind.Absolute);
        return Uri.TryCreate(baseUri, pathOrUrl, out var uri)
            && uri.UserInfo.Length == 0
            && uri.Scheme == baseUri.Scheme
            && uri.IdnHost == baseUri.IdnHost
            && uri.Port == baseUri.Port
                ? uri
                : null;
    }

    /// <summary>将客户端更新通道枚举映射为 APIv3 渠道 slug。</summary>
    public static string ToChannelSlug(UpdateChannel channel)
    {
        return channel switch
        {
            UpdateChannel.Release => "stable",
            UpdateChannel.Beta => "beta",
            UpdateChannel.Dev => "dev",
            _ => "stable"
        };
    }

    private static ApiV3Options LoadDefault()
    {
        var baseUrl = _FirstNonEmpty(
#if DEBUG
            Environment.GetEnvironmentVariable("PCL_APIV3_BASE_URL"),
#endif
            Secrets.ApiV3BaseUrl,
            DefaultBaseUrl);

        var org = _FirstNonEmpty(
#if DEBUG
            Environment.GetEnvironmentVariable("PCL_APIV3_ORG"),
#endif
            Secrets.ApiV3Org,
            DefaultOrganization);

        var project = _FirstNonEmpty(
#if DEBUG
            Environment.GetEnvironmentVariable("PCL_APIV3_PROJECT"),
#endif
            Secrets.ApiV3Project,
            DefaultProject);

        return new ApiV3Options(baseUrl, org, project);
    }

    private static string _FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
            if (!string.IsNullOrWhiteSpace(candidate))
                return candidate.Trim();

        return string.Empty;
    }
}