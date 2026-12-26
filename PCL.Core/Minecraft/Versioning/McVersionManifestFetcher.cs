using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 版本清单拉取源偏好。
/// </summary>
public enum McVersionSourcePreference
{
    /// <summary>优先官方源，失败后回退镜像源。</summary>
    OfficialFirst,

    /// <summary>优先镜像源，失败后回退官方源。</summary>
    MirrorFirst,

    /// <summary>仅使用官方源。</summary>
    OfficialOnly,

    /// <summary>仅使用镜像源。</summary>
    MirrorOnly
}

/// <summary>
/// 一次完整的双源版本清单拉取结果（主源与 UVMC 均成功时返回）。
/// </summary>
public sealed record McVersionFetchResult(
    IReadOnlyList<string> Versions,
    JsonObject PrimaryManifest,
    JsonObject UvmcManifest,
    string PrimarySourceUrl,
    string UvmcSourceUrl);

/// <summary>
/// 双源版本清单原子拉取器（官方/镜像站 + UVMC）。
/// 主源或 UVMC 任一来源全部候选地址失败即视为整次获取失败。
/// </summary>
public static class McVersionManifestFetcher
{
    public const string MojangManifestV2Url = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    public const string MojangManifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";
    public const string BmclapiManifestUrl = "https://bmclapi2.bangbang93.com/mc/game/version_manifest.json";

    public const string UvmcOfficialManifestUrl = "https://zkitefly.github.io/unlisted-versions-of-minecraft/version_manifest.json";
    public const string UvmcMirrorManifestUrl = "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto/version_manifest.json";

    public static IReadOnlyList<string> GetPrimaryUrls(McVersionSourcePreference preference) => preference switch
    {
        McVersionSourcePreference.OfficialOnly => [MojangManifestV2Url, MojangManifestUrl],
        McVersionSourcePreference.MirrorOnly => [BmclapiManifestUrl],
        McVersionSourcePreference.MirrorFirst => [BmclapiManifestUrl, MojangManifestV2Url, MojangManifestUrl],
        _ => [MojangManifestV2Url, MojangManifestUrl, BmclapiManifestUrl]
    };

    public static IReadOnlyList<string> GetUvmcUrls(McVersionSourcePreference preference) => preference switch
    {
        McVersionSourcePreference.OfficialOnly => [UvmcOfficialManifestUrl],
        McVersionSourcePreference.MirrorOnly => [UvmcMirrorManifestUrl],
        McVersionSourcePreference.MirrorFirst => [UvmcMirrorManifestUrl, UvmcOfficialManifestUrl],
        _ => [UvmcOfficialManifestUrl, UvmcMirrorManifestUrl]
    };

    public static Task<McVersionFetchResult> FetchAsync(
        HttpClient httpClient,
        McVersionSourcePreference primaryPreference = McVersionSourcePreference.OfficialFirst,
        McVersionSourcePreference uvmcPreference = McVersionSourcePreference.OfficialFirst,
        CancellationToken cancellationToken = default)
    {
        return FetchAsync(
            async (url, ct) => await httpClient.GetStringAsync(url, ct).ConfigureAwait(false),
            primaryPreference,
            uvmcPreference,
            cancellationToken);
    }

    public static async Task<McVersionFetchResult> FetchAsync(
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        McVersionSourcePreference primaryPreference = McVersionSourcePreference.OfficialFirst,
        McVersionSourcePreference uvmcPreference = McVersionSourcePreference.OfficialFirst,
        CancellationToken cancellationToken = default)
    {
        var primaryTask = _FetchFirstManifestAsync(
            GetPrimaryUrls(primaryPreference),
            "Official/Mirror",
            fetchTextAsync,
            cancellationToken);
        var uvmcTask = _FetchFirstManifestAsync(
            GetUvmcUrls(uvmcPreference),
            "UVMC",
            fetchTextAsync,
            cancellationToken);

        await Task.WhenAll(primaryTask, uvmcTask).ConfigureAwait(false);

        var (primaryManifest, primaryUrl) = await primaryTask.ConfigureAwait(false);
        var (uvmcManifest, uvmcUrl) = await uvmcTask.ConfigureAwait(false);

        var versions = McVersionTimelineBuilder.BuildFromManifests(primaryManifest, uvmcManifest);
        return new McVersionFetchResult(versions, primaryManifest, uvmcManifest, primaryUrl, uvmcUrl);
    }

    private static async Task<(JsonObject Manifest, string Url)> _FetchFirstManifestAsync(
        IReadOnlyList<string> urls,
        string sourceLabel,
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        foreach (var url in urls)
        {
            try
            {
                var text = await fetchTextAsync(url, cancellationToken).ConfigureAwait(false);
                var manifest = (JsonObject)JsonCompat.ParseNode(text);
                return (manifest, url);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            $"获取 {sourceLabel} 版本清单失败（已尝试：{string.Join(", ", urls)}）。",
            lastError);
    }
}
