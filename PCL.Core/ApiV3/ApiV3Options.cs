using System;
using System.Linq;
using PCL.Core.App;

namespace PCL.Core.ApiV3;

/// <summary>APIv3 服务端点与项目标识配置。</summary>
public sealed record ApiV3Options(
    string BaseUrl,
    string Organization,
    string Project)
{
    public const string DefaultBaseUrl = "https://service.pclc.cc";
    public const string DefaultOrganization = "pclc";
    public const string DefaultProject = "pcl-ce";

    /// <summary>当前生效的 APIv3 配置（优先使用编译期注入值，Debug 下允许环境变量覆盖）。</summary>
    public static ApiV3Options Default { get; } = _LoadDefault();

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BaseUrl)
        && !string.IsNullOrWhiteSpace(Organization)
        && !string.IsNullOrWhiteSpace(Project);

    public string NormalizedBaseUrl => BaseUrl.Trim().TrimEnd('/');

    public static PCL.Core.App.UpdateChannel SelectedChannel
    {
        get
        {
            var selected = Config.Update.UpdateChannel;
            return Enum.IsDefined(selected) ? selected : PCL.Core.App.UpdateChannel.Release;
        }
    }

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

    /// <summary>将客户端更新通道枚举映射为 APIv3 渠道 slug。</summary>
    public static string ToChannelSlug(PCL.Core.App.UpdateChannel channel)
    {
        return channel switch
        {
            PCL.Core.App.UpdateChannel.Release => "stable",
            PCL.Core.App.UpdateChannel.Beta => "beta",
            PCL.Core.App.UpdateChannel.Dev => "nightly",
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    public static PCL.Core.App.UpdateChannel InstalledChannel(string version)
    {
        var separator = version.IndexOf('-');
        if (separator < 0)
            return PCL.Core.App.UpdateChannel.Release;

        var suffix = version[(separator + 1)..];
        return suffix.StartsWith("nightly.", StringComparison.OrdinalIgnoreCase)
            ? PCL.Core.App.UpdateChannel.Dev
            : suffix.StartsWith("beta.", StringComparison.OrdinalIgnoreCase)
                ? PCL.Core.App.UpdateChannel.Beta
                : PCL.Core.App.UpdateChannel.Release;
    }

    internal static bool MatchesNightlyCommit(string version, string? commit)
    {
        if (commit is not { Length: 40 } || !commit.All(char.IsAsciiHexDigitLower)) return false;
        const string marker = "-nightly.";
        var separator = version.IndexOf(marker, StringComparison.Ordinal);
        if (separator <= 0
            || version.Length > 64
            || !version.AsSpan(separator + marker.Length).SequenceEqual(commit.AsSpan(0, 12)))
            return false;
        var prefix = version.AsSpan(0, separator);
        return Version.TryParse(prefix, out var parsed)
            && parsed is { Build: >= 0, Revision: -1 }
            && prefix.SequenceEqual(parsed.ToString());
    }

    private static ApiV3Options _LoadDefault()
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
