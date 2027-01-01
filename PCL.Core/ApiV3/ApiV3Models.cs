using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;
using PCL.Core.Updates;

namespace PCL.Core.ApiV3;

/// <summary>APIv3 清单资产支持的分发格式常量。</summary>
public static class ApiV3AssetFormats
{
    public const string SingleFile = "single_file";
    public const string Zip = "zip";
    public const string TarGz = "tar_gz";

    public static bool IsSupported(string? format)
    {
        return string.Equals(format, SingleFile, StringComparison.Ordinal)
            || string.Equals(format, Zip, StringComparison.Ordinal)
            || string.Equals(format, TarGz, StringComparison.Ordinal);
    }
}

public sealed record ApiV3ReleaseFile(
    string Name,
    string Sha256,
    long Bytes,
    bool Publish,
    string? Arch = null,
    bool Sparkle = false,
    string? SparkleSignature = null,
    string? SparkleVersion = null,
    string? Url = null,
    string? Repository = null);

public sealed record ApiV3FeedKey(
    string Scheme,
    string KeyId,
    string SpkiBase64);

public sealed record ApiV3ManifestPatch
{
    [JsonPropertyName("name")] public required string Name { get; init; }

    [JsonPropertyName("sha256")] public required string Sha256 { get; init; }

    [JsonPropertyName("size")] public long Size { get; init; }

    [JsonPropertyName("baseSha256")] public required string BaseSha256 { get; init; }

    [JsonPropertyName("targetSha256")] public required string TargetSha256 { get; init; }

    [JsonPropertyName("urls")] public IReadOnlyList<string> Urls { get; init; } = [];
}

/// <summary>经过完整双签名与防回滚验证的清单结果。</summary>
public sealed record VerifiedManifestResult(
    UpdateReleaseInfo? Release,
    bool FromCache,
    bool IsStale);

/// <summary>本地化发布说明响应。</summary>
public sealed record ApiV3ReleaseNotesResponse
{
    [JsonPropertyName("releaseId")] public required string ReleaseId { get; init; }

    [JsonPropertyName("version")] public required string Version { get; init; }

    [JsonPropertyName("versionCode")] public int VersionCode { get; init; }

    [JsonPropertyName("requestedLocale")]
    public string RequestedLocale { get; init; } = string.Empty;

    [JsonPropertyName("locale")] public string Locale { get; init; } = string.Empty;

    [JsonPropertyName("fallbackUsed")] public bool FallbackUsed { get; init; }

    [JsonPropertyName("availableLocales")]
    public IReadOnlyList<string> AvailableLocales { get; init; } = [];

    [JsonPropertyName("notesMarkdown")] public string NotesMarkdown { get; init; } = string.Empty;

    [JsonPropertyName("githubPublished")] public bool GitHubPublished { get; init; }
}

/// <summary>公开公告分页响应。</summary>
public sealed record ApiV3AnnouncementListResponse
{
    [JsonPropertyName("items")]
    public IReadOnlyList<ApiV3AnnouncementItem> Items { get; init; } = [];

    [JsonPropertyName("nextCursor")] public string? NextCursor { get; init; }

    [JsonPropertyName("requestedLocale")]
    public string RequestedLocale { get; init; } = string.Empty;
}

public sealed record ApiV3AnnouncementItem
{
    [JsonPropertyName("id")] public required string Id { get; init; }

    [JsonPropertyName("title")] public required string Title { get; init; }

    [JsonPropertyName("bodyMarkdown")] public string BodyMarkdown { get; init; } = string.Empty;

    [JsonPropertyName("actions")]
    public IReadOnlyList<ApiV3AnnouncementAction> Actions { get; init; } = [];

    [JsonPropertyName("locale")] public string Locale { get; init; } = string.Empty;

    [JsonPropertyName("fallbackUsed")] public bool FallbackUsed { get; init; }

    [JsonPropertyName("availableLocales")]
    public IReadOnlyList<string> AvailableLocales { get; init; } = [];

    [JsonPropertyName("publishedAt")] public DateTimeOffset PublishedAt { get; init; }

    [JsonPropertyName("pinned")] public bool Pinned { get; init; }
}

public sealed record ApiV3AnnouncementAction
{
    [JsonPropertyName("label")] public required string Label { get; init; }

    [JsonPropertyName("url")] public required string Url { get; init; }
}

/// <summary>联机大厅聚合状态响应。</summary>
public sealed record ApiV3LobbyStatusResponse
{
    [JsonPropertyName("status")] public required string Status { get; init; }

    [JsonPropertyName("observedAt")] public DateTimeOffset? ObservedAt { get; init; }

    [JsonPropertyName("validUntil")] public DateTimeOffset? ValidUntil { get; init; }

    [JsonPropertyName("degradedReason")] public string? DegradedReason { get; init; }

    [JsonPropertyName("services")]
    public IReadOnlyList<ApiV3LobbyServiceStatus> Services { get; init; } = [];
}

public sealed record ApiV3LobbyServiceStatus
{
    [JsonPropertyName("slug")] public required string Slug { get; init; }

    [JsonPropertyName("name")] public required string Name { get; init; }

    [JsonPropertyName("critical")] public bool Critical { get; init; }

    [JsonPropertyName("status")] public required string Status { get; init; }

    [JsonPropertyName("reason")] public string? Reason { get; init; }

    [JsonPropertyName("observedAt")] public DateTimeOffset? ObservedAt { get; init; }

    [JsonPropertyName("validUntil")] public DateTimeOffset? ValidUntil { get; init; }
}

/// <summary>项目元数据响应。</summary>
public sealed record ApiV3ProjectMetadataResponse
{
    [JsonPropertyName("organization")] public ApiV3NamedSlug? Organization { get; init; }

    [JsonPropertyName("project")] public ApiV3ProjectInfo? Project { get; init; }

    [JsonPropertyName("channels")]
    public IReadOnlyList<ApiV3NamedSlug> Channels { get; init; } = [];

    [JsonPropertyName("targets")]
    public IReadOnlyList<ApiV3ProjectTargetInfo> Targets { get; init; } = [];
}

public sealed record ApiV3NamedSlug
{
    [JsonPropertyName("slug")] public required string Slug { get; init; }

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}

public sealed record ApiV3ProjectInfo
{
    [JsonPropertyName("slug")] public required string Slug { get; init; }

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("defaultLocale")] public string DefaultLocale { get; init; } = "zh-CN";

    [JsonPropertyName("supportedLocales")]
    public IReadOnlyList<string> SupportedLocales { get; init; } = [];
}

public sealed record ApiV3ProjectTargetInfo
{
    [JsonPropertyName("platform")] public required string Platform { get; init; }

    [JsonPropertyName("arch")] public required string Arch { get; init; }

    [JsonPropertyName("packageFormat")] public required string PackageFormat { get; init; }

    [JsonPropertyName("delivery")] public required string Delivery { get; init; }

    [JsonPropertyName("label")] public string? Label { get; init; }
}

/// <summary>RFC 9457 application/problem+json 错误体。</summary>
public sealed record ApiV3ProblemDetails
{
    [JsonPropertyName("type")] public string? Type { get; init; }

    [JsonPropertyName("title")] public string? Title { get; init; }

    [JsonPropertyName("status")] public int? Status { get; init; }

    [JsonPropertyName("detail")] public string? Detail { get; init; }

    [JsonPropertyName("code")] public string? Code { get; init; }

    [JsonPropertyName("requestId")] public string? RequestId { get; init; }
}

/// <summary>APIv3 HTTP 协议错误。</summary>
public sealed class ApiV3Exception(
    HttpStatusCode statusCode,
    string? errorCode,
    string message,
    string? requestId = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ErrorCode { get; } = errorCode;

    public string? RequestId { get; } = requestId;
}

/// <summary>APIv3 安全校验错误（签名、摘要、过期、目标不匹配或防回滚拦截）。</summary>
public sealed class ApiV3SecurityException(
    ApiV3SecurityFailureKind kind,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public ApiV3SecurityFailureKind Kind { get; } = kind;
}

public enum ApiV3SecurityFailureKind
{
    InvalidManifestFormat,
    DigestMismatch,
    MissingSignature,
    UntrustedOrRevokedKey,
    InvalidSignature,
    ManifestExpired,
    TargetMismatch,
    ChannelMismatch,
    RollbackDetected
}