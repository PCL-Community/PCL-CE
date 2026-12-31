using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO.Net;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

/// <summary>better-apiv3 公开 API 客户端： 支持条件缓存（ETag / 304）、双签名拉取与校验、防回滚持久化、多语言协商与 RFC 9457 错误解析。</summary>
public sealed partial class ApiV3Client(
    ApiV3Options? options = null,
    ApiV3TrustStore? trustStore = null,
    ApiV3StateStore? stateStore = null,
    Func<HttpClient>? httpClientFactory = null,
    TimeProvider? timeProvider = null)
{
    private readonly Func<HttpClient> _httpClientFactory =
        httpClientFactory ?? (() => NetworkService.GetClient());

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ApiV3TrustStore _trust = trustStore ?? ApiV3TrustStore.Default;

    public static string UserAgent => $"PCL-Community/PCL-CE/{Basics.VersionName} (pclc.cc)";

    public ApiV3Options Options { get; } = options ?? ApiV3Options.Default;

    public ApiV3StateStore StateStore { get; } = stateStore ?? new ApiV3StateStore();

    /// <summary>获取并完整验签指定渠道与目标的更新清单。</summary>
    public async Task<VerifiedManifestResult> GetVerifiedManifestAsync(
        string channel,
        string platform,
        string arch,
        string packageFormat,
        CancellationToken cancellationToken = default,
        bool requireFresh = false)
    {
        var key = AntiRollbackValidator.BuildTargetKey(channel, platform, arch, packageFormat);
        var previous = StateStore.GetTargetState(key);
        var uri = Options.BuildProjectUri($"channels/{Uri.EscapeDataString(channel)}/head");
        for (var attempt = 0;; attempt++)
        {
            using var request = _CreateRequest(HttpMethod.Get, uri, null);
            if (requireFresh)
                request.Headers.CacheControl = new CacheControlHeaderValue
                {
                    NoCache = true
                };
            else if (attempt == 0
                     && previous?.Envelope is not null
                     && EntityTagHeaderValue.TryParse(previous.LastETag, out var tag))
                request.Headers.IfNoneMatch.Add(tag);

            using var response = await _SendAsync(request, cancellationToken, 128 * 1024)
                .ConfigureAwait(false);
            var stale = _HasStaleWarning(response);
            if (requireFresh && stale)
                throw new ApiV3Exception(response.StatusCode, "STALE", "频道状态已过期");
            if (response.StatusCode == HttpStatusCode.NotModified
                && !requireFresh
                && attempt == 0
                && previous is not null)
            {
                var cached = VerifyCachedManifest(
                    previous,
                    channel,
                    platform,
                    arch,
                    packageFormat,
                    stale);
                if (cached is not null) return cached;
                continue;
            }

            await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            var envelope = await response
                .Content.ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            var bundle = await _ReadDelegationAsync(
                    response,
                    previous?.Delegation,
                    cancellationToken)
                .ConfigureAwait(false);
            var trust = _trust.Resolve(bundle, Options.Project, channel);
            var verifier = new ManifestSignatureVerifier(trust, _timeProvider);
            var head = verifier.VerifyHead(envelope, Options.Project, channel, out var hash);
            var state = _CreateState(head, hash, trust, bundle);
            StateStore.CheckSequence(key, state);

            byte[]? index = null;
            if (!state.IsPaused)
            {
                if (previous?.Index is { } bytes
                    && bytes.Length == head.Index.Bytes
                    && Convert.ToHexStringLower(SHA256.HashData(bytes)) == head.Index.Sha256)
                {
                    index = bytes;
                }
                else
                {
                    using var fetch = _CreateRequest(
                        HttpMethod.Get,
                        Options.BuildProjectUri($"indexes/{head.Index.Sha256}.json"),
                        null);
                    using var result = await _SendAsync(fetch, cancellationToken, head.Index.Bytes)
                        .ConfigureAwait(false);
                    await _EnsureSuccessAsync(result, cancellationToken).ConfigureAwait(false);
                    index = await result
                        .Content.ReadAsByteArrayAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var release = index is null
                ? null
                : ManifestSignatureVerifier.VerifyIndex(
                    head,
                    index,
                    platform,
                    arch,
                    packageFormat);
            verifier.CheckValidity(head);
            if (release is not null)
                release = release with
                {
                    SparkleKeys = trust.GetPolicy(
                            Options.Project,
                            channel,
                            _timeProvider.GetUtcNow())
                        .SparkleKeys
                };
            cancellationToken.ThrowIfCancellationRequested();
            StateStore.UpdateTargetState(
                key,
                state with
                {
                    Envelope = envelope,
                    Index = index,
                    LastETag = response.Headers.ETag?.ToString(),
                    LastCheckedAtUtc = _timeProvider.GetUtcNow()
                },
                head.Operation == "renew");
            return new VerifiedManifestResult(release, false, stale);
        }
    }

    private async Task<byte[]?> _ReadDelegationAsync(
        HttpResponseMessage response,
        byte[]? cached,
        CancellationToken cancellationToken)
    {
        if (!response.Headers.TryGetValues("X-ApiV3-Delegation", out var values))
            return cached;
        var digest = values.Single();
        if (digest.Length != 64 || !digest.All(char.IsAsciiHexDigitLower))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "授权摘要无效");
        if (cached is not null && Convert.ToHexStringLower(SHA256.HashData(cached)) == digest)
            return cached;

        using var request = _CreateRequest(
            HttpMethod.Get,
            Options.BuildProjectUri($"delegations/{digest}.json"),
            null);
        using var result =
            await _SendAsync(request, cancellationToken, 512 * 1024).ConfigureAwait(false);
        await _EnsureSuccessAsync(result, cancellationToken).ConfigureAwait(false);
        var bytes =
            await result.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(SHA256.HashData(bytes)) != digest
            ? throw new ApiV3SecurityException(ApiV3SecurityFailureKind.DigestMismatch, "授权摘要不匹配")
            : bytes;
    }

    private static ApiV3TargetState _CreateState(
        ChannelHead head,
        string hash,
        ApiV3TrustStore trust,
        byte[]? bundle)
    {
        return new ApiV3TargetState
        {
            Delegation = bundle,
            DelegationRevision = trust.Revision,
            PolicyHash = trust.PolicyHash,
            ChannelId = head.ChannelId,
            LastDeploymentId = head.ReleaseId.ToString(),
            LastSequence = head.Sequence,
            Epoch = head.Epoch,
            PolicyVersion = head.PolicyVersion,
            PayloadHash = hash,
            IsPaused = head.Operation == "pause"
        };
    }

    internal VerifiedManifestResult? VerifyCachedManifest(
        ApiV3TargetState state,
        string channel,
        string platform,
        string arch,
        string packageFormat,
        bool isStale = false)
    {
        if (state.Envelope is null) return null;
        try
        {
            var trust = _trust.Resolve(state.Delegation, Options.Project, channel);
            var verifier = new ManifestSignatureVerifier(trust, _timeProvider);
            var head = verifier.VerifyHead(state.Envelope, Options.Project, channel, out var hash);
            var verified = _CreateState(head, hash, trust, state.Delegation);
            var key = AntiRollbackValidator.BuildTargetKey(channel, platform, arch, packageFormat);
            StateStore.CheckSequence(key, verified);
            if (verified.IsPaused) return new VerifiedManifestResult(null, true, isStale);
            if (state.Index is null) return null;
            var release = ManifestSignatureVerifier.VerifyIndex(
                head,
                state.Index,
                platform,
                arch,
                packageFormat);
            return new VerifiedManifestResult(
                release with
                {
                    SparkleKeys = trust.GetPolicy(
                            Options.Project,
                            channel,
                            _timeProvider.GetUtcNow())
                        .SparkleKeys
                },
                true,
                isStale);
        }
        catch (ApiV3SecurityException ex)
        {
            LogWrapper.Debug(ex, "ApiV3", "缓存的频道声明或索引未通过验证");
            return null;
        }
    }

    /// <summary>获取本地化发布说明（Markdown）。</summary>
    public async Task<ApiV3ReleaseNotesResponse> GetReleaseNotesAsync(
        string releaseId,
        string? locale = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveLocale = _ResolveLocale(locale);
        var uri = Options.BuildProjectUri(
            $"releases/{Uri.EscapeDataString(releaseId)}/notes?locale={Uri.EscapeDataString(effectiveLocale)}");

        using var request = _CreateRequest(HttpMethod.Get, uri, effectiveLocale);
        using var response = await _SendAsync(request, cancellationToken).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        var notes = await response
            .Content
            .ReadFromJsonAsync<ApiV3ReleaseNotesResponse>(cancellationToken)
            .ConfigureAwait(false);
        if (notes is null
            || !string.Equals(notes.ReleaseId, releaseId, StringComparison.OrdinalIgnoreCase))
            throw new ApiV3Exception(response.StatusCode, "INVALID_RESPONSE", "发布说明与请求的版本不匹配");
        return notes;
    }

    /// <summary>获取按语言与作用域过滤后的公开公告分页列表。</summary>
    public async Task<ApiV3AnnouncementListResponse> GetAnnouncementsAsync(
        string? locale = null,
        string? channel = null,
        string? platform = null,
        string? packageFormat = null,
        string? cursor = null,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var effectiveLocale = _ResolveLocale(locale);
        var queryParts = new List<string>
        {
            $"locale={Uri.EscapeDataString(effectiveLocale)}",
            $"limit={Math.Clamp(limit, 1, 50)}"
        };
        if (!string.IsNullOrWhiteSpace(channel))
            queryParts.Add($"channel={Uri.EscapeDataString(channel)}");
        if (!string.IsNullOrWhiteSpace(platform))
            queryParts.Add($"platform={Uri.EscapeDataString(platform)}");
        if (!string.IsNullOrWhiteSpace(packageFormat))
            queryParts.Add($"package={Uri.EscapeDataString(packageFormat)}");
        if (!string.IsNullOrWhiteSpace(cursor))
            queryParts.Add($"cursor={Uri.EscapeDataString(cursor)}");

        var uri = Options.BuildProjectUri($"announcements?{string.Join("&", queryParts)}");
        using var request = _CreateRequest(HttpMethod.Get, uri, effectiveLocale);
        using var response = await _SendAsync(request, cancellationToken).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await response
                .Content
                .ReadFromJsonAsync<ApiV3AnnouncementListResponse>(cancellationToken)
                .ConfigureAwait(false)
            ?? new ApiV3AnnouncementListResponse();
    }

    /// <summary>获取联机大厅实时健康状态。</summary>
    public async Task<ApiV3LobbyStatusResponse> GetLobbyStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var uri = Options.BuildProjectUri("lobby/status");
        using var request = _CreateRequest(HttpMethod.Get, uri, null);
        using var response = await _SendAsync(request, cancellationToken).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        var bytes = await response
            .Content.ReadAsByteArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return JsonSerializer.Deserialize<ApiV3LobbyStatusResponse>(bytes)
            ?? throw new ApiV3Exception(response.StatusCode, "INVALID_RESPONSE", "联机大厅状态响应为空");
    }

    /// <summary>获取项目元数据（渠道与构建目标列表）。</summary>
    public async Task<ApiV3ProjectMetadataResponse> GetProjectMetadataAsync(
        CancellationToken cancellationToken = default)
    {
        var uri = Options.BuildProjectUri(string.Empty);
        using var request = _CreateRequest(HttpMethod.Get, uri, null);
        using var response = await _SendAsync(request, cancellationToken).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        var bytes = await response
            .Content.ReadAsByteArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return JsonSerializer.Deserialize<ApiV3ProjectMetadataResponse>(bytes)
            ?? throw new ApiV3Exception(response.StatusCode, "INVALID_RESPONSE", "项目元数据响应为空");
    }

    private HttpRequestMessage _CreateRequest(HttpMethod method, Uri uri, string? locale)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        if (!string.IsNullOrWhiteSpace(locale))
            request.Headers.TryAddWithoutValidation("Accept-Language", locale);

        return request;
    }

    private async Task<HttpResponseMessage> _SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        int maxBytes = 16 * 1024 * 1024)
    {
        var client = _httpClientFactory();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(client.Timeout);
        var response = await client
            .SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                deadline.Token)
            .ConfigureAwait(false);
        try
        {
            var limit = response.IsSuccessStatusCode ? maxBytes : 64 * 1024;
            await response.Content.LoadIntoBufferAsync(limit, deadline.Token).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static async Task _EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        ApiV3ProblemDetails? problem = null;
        try
        {
            var rawBody = await response
                .Content.ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(rawBody))
                problem = JsonSerializer.Deserialize<ApiV3ProblemDetails>(rawBody);
        }
        catch (JsonException)
        {
            problem = null;
        }

        var message = !string.IsNullOrWhiteSpace(problem?.Detail) ? problem.Detail : problem?.Title;
        if (string.IsNullOrWhiteSpace(message))
            message = Lang.Text("Update.Error.Http", (int)response.StatusCode);

        throw new ApiV3Exception(response.StatusCode, problem?.Code, message, problem?.RequestId);
    }

    private static string _ResolveLocale(string? locale)
    {
        return !string.IsNullOrWhiteSpace(locale)
            ? locale.Trim()
            : LocalizationService.CurrentLanguage.Code;
    }

    private static bool _HasStaleWarning(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues("Warning", out var values)
            && values.Any(v => v.Contains("110", StringComparison.Ordinal));
    }
}