using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO.Net;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

/// <summary>better-apiv3 公开 API 客户端： 支持条件缓存（ETag / 304）、双签名拉取与校验、防回滚持久化、多语言协商与 RFC 9457 错误解析。</summary>
public sealed partial class ApiV3Client
{
    private readonly Func<HttpClient> _httpClientFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ManifestSignatureVerifier _verifier;

    public ApiV3Client(
        ApiV3Options? options = null,
        ApiV3TrustStore? trustStore = null,
        ApiV3StateStore? stateStore = null,
        Func<HttpClient>? httpClientFactory = null,
        TimeProvider? timeProvider = null)
    {
        Options = options ?? ApiV3Options.Default;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _verifier = new ManifestSignatureVerifier(
            trustStore ?? ApiV3TrustStore.Default,
            _timeProvider);
        StateStore = stateStore ?? new ApiV3StateStore();
        _httpClientFactory = httpClientFactory ?? (() => NetworkService.GetClient());
    }

    public ApiV3Options Options { get; }

    public ApiV3StateStore StateStore { get; }

    /// <summary>获取并完整验签指定渠道与目标的更新清单。</summary>
    public async Task<VerifiedManifestResult> GetVerifiedManifestAsync(
        string channel,
        string platform,
        string arch,
        string packageFormat,
        CancellationToken cancellationToken = default)
    {
        var targetKey =
            AntiRollbackValidator.BuildTargetKey(channel, platform, arch, packageFormat);
        var previous = StateStore.GetTargetState(targetKey);

        var query = $"platform={Uri.EscapeDataString(platform)}"
            + $"&arch={Uri.EscapeDataString(arch)}"
            + $"&package_format={Uri.EscapeDataString(packageFormat)}";
        var uri = Options.BuildProjectUri($"updates/{Uri.EscapeDataString(channel)}?{query}");

        using var request = _CreateRequest(HttpMethod.Get, uri, null);
        if (!string.IsNullOrWhiteSpace(previous?.LastETag)
            && !string.IsNullOrWhiteSpace(previous.CachedManifestRawJson))
            request.Headers.TryAddWithoutValidation("If-None-Match", previous.LastETag);

        using var response = await _SendAsync(request, cancellationToken).ConfigureAwait(false);
        var isStale = _HasStaleWarning(response);
        if (isStale)
            LogWrapper.Warn("ApiV3", $"更新清单响应携带陈旧缓存警告（Warning: 110）：{uri}");

        if (response.StatusCode == HttpStatusCode.NotModified
            && previous is not null
            && !string.IsNullOrWhiteSpace(previous.CachedManifestRawJson))
        {
            var cached = VerifyCachedManifest(
                previous,
                channel,
                platform,
                arch,
                packageFormat,
                response.Headers.Date,
                isStale);
            return cached
                ?? await _FetchAndVerifyManifestUnconditionalAsync(
                        uri,
                        targetKey,
                        previous,
                        channel,
                        platform,
                        arch,
                        packageFormat,
                        cancellationToken)
                    .ConfigureAwait(false);
        }

        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await _VerifyAndPersistManifestResponseAsync(
                response,
                targetKey,
                previous,
                channel,
                platform,
                arch,
                packageFormat,
                isStale,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal VerifiedManifestResult? VerifyCachedManifest(
        ApiV3TargetState state,
        string channel,
        string platform,
        string arch,
        string packageFormat,
        DateTimeOffset? serverDate = null,
        bool isStale = false)
    {
        if (string.IsNullOrWhiteSpace(state.CachedManifestRawJson)
            || string.IsNullOrWhiteSpace(state.CachedMlDsaSignature)
            || string.IsNullOrWhiteSpace(state.CachedRsaSignature))
            return null;

        try
        {
            var manifest = _verifier.Verify(
                Encoding.UTF8.GetBytes(state.CachedManifestRawJson),
                Convert.FromBase64String(state.CachedMlDsaSignature),
                Convert.FromBase64String(state.CachedRsaSignature),
                new ManifestVerificationExpectation(
                    channel,
                    platform,
                    arch,
                    packageFormat,
                    state.CachedManifestSha256,
                    serverDate),
                out var sha256);
            var key = AntiRollbackValidator.BuildTargetKey(channel, platform, arch, packageFormat);
            AntiRollbackValidator.Validate(StateStore.GetTargetState(key), manifest);
            return new VerifiedManifestResult(
                manifest,
                sha256,
                state.CachedManifestRawJson,
                true,
                isStale);
        }
        catch (Exception ex) when (ex is ApiV3SecurityException or FormatException)
        {
            LogWrapper.Debug(ex, "ApiV3", "缓存清单校验失败");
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

    private async Task<VerifiedManifestResult> _FetchAndVerifyManifestUnconditionalAsync(
        Uri uri,
        string targetKey,
        ApiV3TargetState? previous,
        string channel,
        string platform,
        string arch,
        string packageFormat,
        CancellationToken cancellationToken)
    {
        using var request = _CreateRequest(HttpMethod.Get, uri, null);
        using var response = await _SendAsync(request, cancellationToken).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        var isStale = _HasStaleWarning(response);
        return await _VerifyAndPersistManifestResponseAsync(
                response,
                targetKey,
                previous,
                channel,
                platform,
                arch,
                packageFormat,
                isStale,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<VerifiedManifestResult> _VerifyAndPersistManifestResponseAsync(
        HttpResponseMessage response,
        string targetKey,
        ApiV3TargetState? previous,
        string channel,
        string platform,
        string arch,
        string packageFormat,
        bool isStale,
        CancellationToken cancellationToken)
    {
        var rawBytes =
            await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var computedSha256 = Convert.ToHexStringLower(SHA256.HashData(rawBytes));

        var expectedDigestSha256 = _ExtractSha256FromContentDigest(response)
            ?? _ExtractSha256FromETag(response.Headers.ETag?.Tag);

        var (mlDsaUri, rsaUri) = _ResolveSignatureUris(response, computedSha256);

        var mlDsaTask = _DownloadSignatureBytesAsync(mlDsaUri, cancellationToken);
        var rsaTask = _DownloadSignatureBytesAsync(rsaUri, cancellationToken);
        await Task.WhenAll(mlDsaTask, rsaTask).ConfigureAwait(false);

        var expectation = new ManifestVerificationExpectation(
            channel,
            platform,
            arch,
            packageFormat,
            expectedDigestSha256,
            response.Headers.Date);

        var manifest = _verifier.Verify(
            rawBytes,
            mlDsaTask.Result,
            rsaTask.Result,
            expectation,
            out var verifiedSha256);

        AntiRollbackValidator.Validate(previous, manifest);

        var rawJson = Encoding.UTF8.GetString(rawBytes);
        var etag = response.Headers.ETag?.Tag ?? $"\"{verifiedSha256}\"";
        StateStore.UpdateTargetState(
            targetKey,
            new ApiV3TargetState
            {
                LastSequence = manifest.Deployment.Sequence,
                LastPublicationSequence = manifest.Deployment.PublicationSequence,
                LastDeploymentId = manifest.Deployment.Id,
                LastETag = etag,
                CachedManifestSha256 = verifiedSha256,
                CachedManifestRawJson = rawJson,
                CachedMlDsaSignature = Convert.ToBase64String(mlDsaTask.Result),
                CachedRsaSignature = Convert.ToBase64String(rsaTask.Result),
                IsPaused = manifest.Paused,
                LastCheckedAtUtc = _timeProvider.GetUtcNow()
            });

        return new VerifiedManifestResult(
            manifest,
            verifiedSha256,
            rawJson,
            false,
            isStale);
    }

    private (Uri MlDsaUri, Uri RsaUri) _ResolveSignatureUris(
        HttpResponseMessage response,
        string manifestSha256)
    {
        Uri? mlDsaUri = null;
        Uri? rsaUri = null;

        if (response.Headers.TryGetValues("Link", out var linkHeaders))
            foreach (var header in linkHeaders)
            foreach (Match match in _LinkHeaderRegex().Matches(header))
            {
                var href = match.Groups["href"].Value;
                var paramsText = match.Groups["params"].Value;
                if (!paramsText.Contains("rel=\"signature\"", StringComparison.OrdinalIgnoreCase)
                    && !paramsText.Contains("rel=signature", StringComparison.OrdinalIgnoreCase))
                    continue;

                var uri = Options.ResolveSignatureUri(href);
                if (uri is null) continue;
                if (uri.AbsolutePath.EndsWith(".mldsa", StringComparison.OrdinalIgnoreCase))
                    mlDsaUri = uri;
                else if (uri.AbsolutePath.EndsWith(".rsa", StringComparison.OrdinalIgnoreCase))
                    rsaUri = uri;
            }

        mlDsaUri ??= Options.BuildProjectUri($"manifests/{manifestSha256}.json.mldsa");
        rsaUri ??= Options.BuildProjectUri($"manifests/{manifestSha256}.json.rsa");
        return (mlDsaUri, rsaUri);
    }

    private async Task<byte[]> _DownloadSignatureBytesAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        using var request = _CreateRequest(HttpMethod.Get, uri, null);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));

        using var response =
            await _SendAsync(request, cancellationToken, 64 * 1024).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private HttpRequestMessage _CreateRequest(HttpMethod method, Uri uri, string? locale)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation(
            "User-Agent",
            $"PCL-Community/PCL-CE/{Basics.VersionName} (pclc.cc)");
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

        var message = problem?.Detail
            ?? problem?.Title
            ?? $"APIv3 请求失败（HTTP {(int)response.StatusCode}）";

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

    private static string? _ExtractSha256FromContentDigest(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Content-Digest", out var values))
            return null;

        foreach (var value in values)
        {
            var match = _ContentDigestSha256Regex().Match(value);
            if (!match.Success) continue;
            try
            {
                var bytes = Convert.FromBase64String(match.Groups["b64"].Value);
                if (bytes.Length == 32)
                    return Convert.ToHexStringLower(bytes);
            }
            catch
            {
                // ignore malformed header
            }
        }

        return null;
    }

    private static string? _ExtractSha256FromETag(string? etag)
    {
        if (string.IsNullOrWhiteSpace(etag))
            return null;
        var cleaned = etag.Trim();
        if (cleaned.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[2..];
        cleaned = cleaned.Trim('"').ToLowerInvariant();
        return cleaned.Length == 64 && cleaned.All(Uri.IsHexDigit) ? cleaned : null;
    }

    [GeneratedRegex(@"<(?<href>[^>]+)>(?<params>[^,]*)", RegexOptions.CultureInvariant)]
    private static partial Regex _LinkHeaderRegex();

    [GeneratedRegex(
        @"sha-256=:(?<b64>[A-Za-z0-9+/=]+):",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _ContentDigestSha256Regex();
}