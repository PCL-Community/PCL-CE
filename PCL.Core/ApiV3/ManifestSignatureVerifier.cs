using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using PCL.Core.Updates;
using PCL.Core.Utils;

namespace PCL.Core.ApiV3;

internal sealed record IndexReference(string Sha256, int Bytes);

internal sealed record ChannelHead(
    Guid OrgId,
    Guid ProjectId,
    string Project,
    Guid ChannelId,
    string Channel,
    long Epoch,
    long PolicyVersion,
    long Sequence,
    string Operation,
    Guid ReleaseId,
    string AuthorizationSha256,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    IndexReference Index);

internal sealed record IndexTarget(
    string Platform,
    string Arch,
    string PackageFormat,
    string Format,
    string Name,
    long Bytes,
    string Sha256,
    string Url,
    string[]? Mirrors = null,
    ApiV3ManifestPatch[]? Patches = null,
    string[]? Repositories = null,
    RepositoryPackage[]? RepositoryPackages = null);

internal sealed record ReleaseIndex(
    Guid OrgId,
    Guid ProjectId,
    string Project,
    Guid ChannelId,
    string Channel,
    Guid ReleaseId,
    long RepositoryId,
    string Commit,
    string Version,
    int VersionCode,
    string Changes,
    IndexTarget[] Targets,
    ApiV3ReleaseFile[]? Files = null);

internal sealed class ManifestSignatureVerifier(
    ApiV3TrustStore trustStore,
    TimeProvider timeProvider)
{
    internal ChannelHead VerifyHead(
        byte[] envelope,
        string project,
        string channel,
        out string payloadHash)
    {
        var policy = trustStore.GetPolicy(project, channel, timeProvider.GetUtcNow());
        var payload = DsseEnvelope
            .Parse<DsseEnvelope>(envelope)
            .Verify(policy.PayloadType, policy.Keys);
        var head = DsseEnvelope.Parse<ChannelHead>(payload);
        if (head.OrgId != policy.OrgId
            || head.ProjectId != policy.ProjectId
            || head.Project != project
            || head.ChannelId != policy.ChannelId
            || head.Channel != channel
            || head.Epoch != policy.Epoch
            || head.PolicyVersion != policy.PolicyVersion)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.ChannelMismatch,
                "频道声明与本地授权不匹配");

        if (head.Sequence <= 0
            || head.Operation is not ("publish" or "renew" or "pause")
            || head.ReleaseId == Guid.Empty
            || !_IsHex(head.AuthorizationSha256, 64)
            || !_IsHex(head.Index.Sha256, 64)
            || head.Index.Bytes is <= 0 or > 16 * 1024 * 1024
            || head.IssuedAt == default
            || head.IssuedAt >= head.ExpiresAt)
            throw _Invalid("频道声明字段无效");
        payloadHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        CheckValidity(head);
        return head;
    }

    internal void CheckValidity(ChannelHead head)
    {
        var now = timeProvider.GetUtcNow();
        trustStore.GetPolicy(head.Project, head.Channel, now);
        if (now >= head.ExpiresAt || now < head.IssuedAt)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.ManifestExpired,
                "频道声明尚未生效或已过期，请检查系统时间");
    }

    internal static UpdateReleaseInfo VerifyIndex(
        ChannelHead head,
        byte[] bytes,
        string platform,
        string arch,
        string packageFormat)
    {
        if (bytes.Length != head.Index.Bytes
            || Convert.ToHexStringLower(SHA256.HashData(bytes)) != head.Index.Sha256)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.DigestMismatch,
                "发布索引的长度或摘要不匹配");

        var index = DsseEnvelope.Parse<ReleaseIndex>(bytes);
        if (index.OrgId != head.OrgId
            || index.ProjectId != head.ProjectId
            || index.Project != head.Project
            || index.ChannelId != head.ChannelId
            || index.Channel != head.Channel
            || index.ReleaseId != head.ReleaseId)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.ChannelMismatch,
                "发布索引与频道声明不匹配");
        if (index.RepositoryId <= 0
            || !_IsHex(index.Commit, 40)
            || index.VersionCode <= 0
            || !_VersionMatches(index.Version, head.Channel, index.Commit)
            || index.Targets.Length == 0)
            throw _Invalid("发布索引缺少版本、来源或更新目标");

        var files = new Dictionary<string, ApiV3ReleaseFile>(StringComparer.Ordinal);
        foreach (var file in index.Files ?? [])
            if (file is null
                || string.IsNullOrWhiteSpace(file.Name)
                || file.Name is "." or ".."
                || file.Name.IndexOfAny(['/', '\\', ':', '\0']) >= 0
                || !files.TryAdd(file.Name, file)
                || !_IsHex(file.Sha256, 64)
                || file.Bytes <= 0
                || (file.Url is not null && !_IsHttps(file.Url)))
                throw _Invalid("发布文件无效或重复");

        var targets = new HashSet<(string, string, string)>();
        IndexTarget? selected = null;
        foreach (var item in index.Targets)
        {
            if (item is null
                || !targets.Add((item.Platform, item.Arch, item.PackageFormat))
                || item.Arch is not ("x64" or "arm64")
                || item.Bytes <= 0
                || (item.Platform, item.PackageFormat, item.Format) is not
                (("windows", "portable", ApiV3AssetFormats.SingleFile)
                or ("linux", "tar-gz", ApiV3AssetFormats.TarGz)
                or ("macos", "macos-app", ApiV3AssetFormats.Zip))
                || !_IsHex(item.Sha256, 64)
                || !_IsHttps(item.Url)
                || string.IsNullOrWhiteSpace(item.Name)
                || item.Name is "." or ".."
                || item.Name.IndexOfAny(['/', '\\', ':', '\0']) >= 0
                || item.Mirrors?.Any(url => !_IsHttps(url)) == true)
                throw _Invalid("更新目标重复或下载信息无效");

            if (
                item.Repositories is { Length: > 0 } repositories
                && (item.Platform != "linux"
                    || repositories.Any(format => format is not ("apt" or "rpm"))
                    || repositories.Distinct().Count() != repositories.Length))
                throw _Invalid("软件源格式无效或重复");
            var packages = item.RepositoryPackages ?? [];
            if (packages.Length != (item.Repositories?.Length ?? 0)
                || packages.Any(pkg => pkg is null
                    || !pkg.MatchesTarget(head.Channel, item.Arch, files)
                    || item.Repositories?.Contains(pkg.Repository) != true)
                || packages.Select(p => p.Repository).Distinct().Count() != packages.Length)
                throw _Invalid("软件包与当前频道、架构或构建文件不匹配");
            if (
                (item.Patches ?? [])
                .Any(patch => patch is null
                    || patch.Size <= 0
                    || !_IsHex(patch.Sha256, 64)
                    || !_IsHex(patch.BaseSha256, 64)
                    || patch.TargetSha256 != item.Sha256
                    || patch.Name != $"{patch.BaseSha256}_{item.Sha256}.patch"
                    || patch.Urls.Count == 0
                    || patch.Urls.Any(url => !_IsHttps(url))))
                throw _Invalid("增量补丁与更新目标不匹配");
            if (index.Files is not null
                && (!files.TryGetValue(item.Name, out var source)
                    || source.Sha256 != item.Sha256
                    || source.Bytes != item.Bytes))
                throw _Invalid("更新目标与发布文件不一致");

            if (item.Platform == platform
                && item.Arch == arch
                && item.PackageFormat == packageFormat)
                selected = item;
        }

        if (selected is null)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.TargetMismatch,
                "发布索引不包含此安装目标");
        return new UpdateReleaseInfo(
            head.ReleaseId.ToString(),
            head.Sequence,
            head.ReleaseId.ToString(),
            head.Channel,
            index.Version,
            index.VersionCode,
            selected.Name,
            selected.Format,
            selected.Sha256,
            selected.Bytes,
            [selected.Url, .. selected.Mirrors ?? []],
            selected.Patches ?? [],
            index.Changes,
            head.IssuedAt,
            "direct",
            Commit: index.Commit,
            Files: index.Files,
            RepositoryPackages: selected.RepositoryPackages,
            Repositories: selected.Repositories,
            ExpiresAt: head.ExpiresAt);
    }

    private static bool _VersionMatches(string version, string channel, string commit)
    {
        if (channel == "nightly")
            return ApiV3Options.MatchesNightlyCommit(version, commit);
        if (version.Length is 0 or > 64
            || !char.IsAsciiDigit(version[0])
            || version.Contains('+')
            || !RegexPatterns.SemVer.IsMatch(version))
            return false;
        var separator = version.IndexOf('-');
        return separator < 0
            ? channel == "stable"
            : channel == "beta"
            && version.AsSpan(separator + 1).StartsWith("beta.", StringComparison.Ordinal);
    }

    private static bool _IsHttps(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Length > 0
            && uri.UserInfo.Length == 0;
    }

    private static bool _IsHex(string value, int length)
    {
        return value.Length == length && value.All(char.IsAsciiHexDigitLower);
    }

    private static ApiV3SecurityException _Invalid(string message)
    {
        return new ApiV3SecurityException(ApiV3SecurityFailureKind.InvalidManifestFormat, message);
    }
}