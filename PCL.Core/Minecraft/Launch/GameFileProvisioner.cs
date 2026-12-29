using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.IO;
using PCL.Core.IO.Download;
using PCL.Core.IO.Net;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Platform;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Launch;

public sealed record GameFileProvisionResult(
    int Downloaded,
    int Failed,
    IReadOnlyList<string> Errors);

/// <summary>按文件计划下载缺失的客户端、支持库、资源与额外文件。</summary>
public sealed class GameFileProvisioner(
    IDownloadService? downloadService = null,
    LaunchResourceProvisioner? resources = null)
{
    private readonly IDownloadService _download =
        downloadService ?? new DownloadService();

    private readonly LaunchResourceProvisioner _resources =
        resources ?? new LaunchResourceProvisioner();

    public async Task<GameFileProvisionResult> ProvisionAsync(
        MinecraftInstance instance,
        GameFilePlan plan,
        LaunchCredential? credential,
        ILaunchSettings settings,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var skipVerification = settings.DisableFileVerification;
        var preferOfficial = settings.PreferOfficialSource;

        if (plan.Libraries.FirstOrDefault(static lib =>
                lib.LocalPath.Contains(
                    "transformer-discovery-service",
                    StringComparison.OrdinalIgnoreCase)) is { LocalPath: var transformerPath }
            && !File.Exists(transformerPath))
            _resources.TryExtract(
                "Resources/transformer.jar",
                Path.GetFileName(transformerPath),
                Path.GetDirectoryName(transformerPath));

        var errors = new ConcurrentQueue<string>();
        var downloaded = 0;
        DownloadRequest? assetIndexRequest = null;
        if (plan.AssetIndex is { } assetIndex)
        {
            var expectation = assetIndex.Expectation with
            {
                IsJson = true,
                ValidateJson = AssetIndexReader.ValidateIndex
            };
            var cachedIndex = skipVerification
                ? expectation with
                {
                    ActualSize = -1,
                    Hash = null
                }
                : expectation;
            if (!cachedIndex.IsSatisfied(assetIndex.LocalPath))
            {
                if (string.IsNullOrWhiteSpace(assetIndex.Url))
                    return new GameFileProvisionResult(
                        0,
                        1,
                        [$"资源索引无效且没有下载地址：{assetIndex.LocalPath}"]);
                assetIndexRequest = new DownloadRequest(
                    assetIndex.LocalPath,
                    DownloadSourceOrder.Client(assetIndex.Url, preferOfficial),
                    expectation);
            }
        }

        if (assetIndexRequest is not null)
        {
            var indexResult = await _download
                .DownloadAsync(assetIndexRequest, null, cancellationToken)
                .ConfigureAwait(false);
            if (indexResult.Success)
                downloaded++;
            else
                errors.Enqueue(
                    indexResult.Error?.Message
                    ?? $"下载失败：{assetIndexRequest.LocalPath}");
        }

        if (!errors.IsEmpty)
            return new GameFileProvisionResult(
                downloaded,
                errors.Count,
                [.. errors]);

        var assetObjects = plan switch
        {
            { Assets: [_, ..] existing }
                when assetIndexRequest is null
                => existing,
            { AssetIndex: { } index }
                => AssetIndexReader.ReadObjects(instance, index),
            _ => []
        };

        List<DownloadRequest> requests =
        [
            .. plan.ClientJar is { Url.Length: > 0 } client
            && (!skipVerification || !File.Exists(client.LocalPath))
                ?
                [
                    new DownloadRequest(
                        client.LocalPath,
                        DownloadSourceOrder.Client(client.Url, preferOfficial),
                        client.Expectation)
                ]
                : ReadOnlySpan<DownloadRequest>.Empty,

            ..
            from lib in plan.Libraries
            where !lib.IsLocal && NeedsDownload(lib.LocalPath, lib.Expectation)
            let primaryUrl = lib.Urls.FirstOrDefault()
                ?? "https://libraries.minecraft.net/"
                + Path
                    .GetRelativePath(
                        instance.LibrariesDirectory,
                        lib.LocalPath)
                    .Replace(Path.DirectorySeparatorChar, '/')
            select new DownloadRequest(
                lib.LocalPath,
                [
                    .. DownloadSourceOrder
                        .Libraries(primaryUrl, preferOfficial)
                        .Concat(lib.Urls.Skip(1))
                        .Distinct()
                ],
                lib.Expectation),

            ..
            from asset in assetObjects
            where NeedsDownload(asset.LocalPath, asset.Expectation)
            select new DownloadRequest(
                asset.LocalPath,
                DownloadSourceOrder.Assets(asset.Url, preferOfficial),
                asset.Expectation),

            .. await _CreateExtraRequestsAsync(plan, credential, settings, cancellationToken)
                .ConfigureAwait(false),

            .. instance.Info switch
            {
                { HasLabyMod: true } => await _CreateLabyModRequestsAsync(
                        instance,
                        skipVerification,
                        cancellationToken)
                    .ConfigureAwait(false),
                _ => []
            }
        ];

        var unique = requests.DistinctBy(request => request.LocalPath).ToArray();
        var completed = 0;
        await Parallel
            .ForEachAsync(
                unique,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = 8,
                    CancellationToken = cancellationToken
                },
                async (request, token) =>
                {
                    var result = await _download
                        .DownloadAsync(request, null, token)
                        .ConfigureAwait(false);
                    if (result.Success)
                        Interlocked.Increment(ref downloaded);
                    else
                        errors.Enqueue(result.Error?.Message ?? $"下载失败：{request.LocalPath}");
                    progress?.Report((double)Interlocked.Increment(ref completed) / unique.Length);
                })
            .ConfigureAwait(false);

        progress?.Report(1d);
        foreach (var error in errors)
            LogWrapper.Warn("Launch", error);
        return new GameFileProvisionResult(downloaded, errors.Count, [.. errors]);

        bool NeedsDownload(string path, FileExpectation expectation)
        {
            return skipVerification
                ? !File.Exists(path)
                : !expectation.IsSatisfied(path);
        }
    }

    private async Task<IReadOnlyList<DownloadRequest>> _CreateExtraRequestsAsync(
        GameFilePlan plan,
        LaunchCredential? credential,
        ILaunchSettings settings,
        CancellationToken cancellationToken)
    {
        if (plan.ExtraFiles.FirstOrDefault(static f => f.Name == "transformer") is
                { LocalPath: var transformerPath }
            && !File.Exists(transformerPath))
            _resources.TryExtract("Resources/transformer.jar", "transformer.jar");

        return
        [
            .. await TryCreateAuthlibRequestAsync().ConfigureAwait(false) is { } authlibReq
                ? [authlibReq]
                : new List<DownloadRequest>(),
            .. TryCreateMesaRequest() is { } mesaReq
                ? [mesaReq]
                : new List<DownloadRequest>()
        ];

        async Task<DownloadRequest?> TryCreateAuthlibRequestAsync()
        {
            if (plan.ExtraFiles.FirstOrDefault(static f => f.Name == "authlib-injector")
                    is not { LocalPath: var localPath }
                || !string.Equals(credential?.Type, "Auth", StringComparison.OrdinalIgnoreCase))
                return null;

            try
            {
                var json = await _FetchJsonAsync(
                        "https://authlib-injector.yushi.moe/artifact/latest.json",
                        cancellationToken)
                    .ConfigureAwait(false);

                if (json["download_url"]?.ToString() is not { Length: > 0 } url)
                    throw new InvalidDataException("缺少 authlib-injector 下载地址");

                var hash = json["checksums"]?["sha256"]?.ToString();
                if (hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit))
                    throw new InvalidDataException("缺少有效的 authlib-injector SHA256");

                return new FileExpectation(Hash: hash).IsSatisfied(localPath)
                    ? null
                    : new DownloadRequest(
                        localPath,
                        [
                            url,
                            url.Replace(
                                "authlib-injector.yushi.moe",
                                "bmclapi2.bangbang93.com/mirrors/authlib-injector")
                        ],
                        new FileExpectation(Hash: hash));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (!HasInjector(localPath))
                    throw new LaunchException("无法获取 authlib-injector 信息，且本地没有可用的登录组件", ex);

                LogWrapper.Warn(ex, "Launch", "获取 authlib-injector 信息失败，使用本地缓存");
                return null;
            }
        }

        DownloadRequest? TryCreateMesaRequest()
        {
            if (plan.ExtraFiles.FirstOrDefault(static f => f.Name == "mesa-loader")
                    is not { LocalPath: var localPath }
                || IsRendererAvailableLocally(settings, localPath))
                return null;

            var arch = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => "x64"
            };

            var url = "https://mirrors.cloud.tencent.com/nexus/repository/maven-public/"
                + $"org/glavo/mesa-loader-windows/{JvmArgumentBuilder.MesaLoaderWindowsVersion}/"
                + $"mesa-loader-windows-{JvmArgumentBuilder.MesaLoaderWindowsVersion}-{arch}.jar";

            return new DownloadRequest(localPath, [url], new FileExpectation());
        }
    }

    private static async Task<IReadOnlyList<DownloadRequest>> _CreateLabyModRequestsAsync(
        MinecraftInstance instance,
        bool skipVerification,
        CancellationToken cancellationToken)
    {
        if (instance.Json["labymod_data"]?["channelType"]?.ToString() is not
            { Length: > 0 } channel)
            return [];

        try
        {
            var manifest = await _FetchJsonAsync(
                    $"https://releases.r2.labymod.net/api/v1/manifest/{channel}/latest.json",
                    cancellationToken)
                .ConfigureAwait(false);

            if (manifest["assets"] is not JsonObject assets)
                throw new LaunchException("LabyMod 资源清单缺少 assets");

            var commit = manifest["commitReference"]?.ToString() ?? string.Empty;
            var assetsDir = Path.Combine(instance.GameDirectory, "labymod-neo", "assets");

            return
            [
                ..
                from pair in assets
                let sha1 = pair.Value?.ToString()
                where sha1 is { Length: > 0 }
                let localPath = GetLabyModAssetPath(assetsDir, pair.Key)
                where localPath is not null && (!skipVerification || !File.Exists(localPath))
                select new DownloadRequest(
                    localPath,
                    [
                        $"https://releases.r2.labymod.net/api/v1/download/assets/labymod4/{channel}/{commit}/{pair.Key}/{sha1}.jar"
                    ],
                    new FileExpectation(Hash: sha1))
            ];
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", "获取 LabyMod 资源清单失败");
            throw new LaunchException("获取 LabyMod 资源清单失败，无法确认资源完整性", ex);
        }
    }

    internal static string? GetLabyModAssetPath(string assetsDir, string key)
    {
        if (!Files.IsSafeRelativePath(key))
            return null;

        var path = Path.GetFullPath(Path.Combine(assetsDir, $"{key.Replace('\\', '/')}.jar"));
        return Files.IsPathWithinDirectory(path, assetsDir) ? path : null;
    }

    internal static bool HasInjector(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            if (archive.GetEntry("META-INF/MANIFEST.MF") is not { } manifest)
                return false;

            using var reader = new StreamReader(manifest.Open());
            while (reader.ReadLine() is { Length: > 0 } line)
                if (line.StartsWith("Premain-Class:", StringComparison.OrdinalIgnoreCase))
                {
                    var name = line["Premain-Class:".Length..].Trim().Replace('.', '/');
                    return archive.GetEntry(name + ".class") is { Length: > 0 };
                }

            return false;
        }
        catch (Exception ex) when (
            ex is IOException
                or InvalidDataException
                or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool IsRendererAvailableLocally(ILaunchSettings settings)
    {
        return IsRendererAvailableLocally(settings, LaunchPaths.MesaLoader);
    }

    internal static bool IsRendererAvailableLocally(int renderer, string loaderPath) =>
        renderer == 0 || File.Exists(loaderPath);

    internal static bool IsRendererAvailableLocally(ILaunchSettings settings, string loaderPath)
    {
        if (GameRendererSelection.Capabilities.RendererBackend
            != RendererBackend.MesaLoaderWindows)
            return true;

        return GameRendererSelection.Resolve(settings) == GameRenderer.Default
               || File.Exists(loaderPath);
    }

    private static async Task<JsonObject> _FetchJsonAsync(string url, CancellationToken token)
    {
        return JsonCompat.ParseNode(
                    await NetworkService
                        .GetClient()
                        .GetStringAsync(url, token)
                        .ConfigureAwait(false))
                as JsonObject
            ?? throw new InvalidOperationException("JSON 顶层不是对象");
    }
}

/// <summary>按配置生成官方源与镜像源的尝试顺序。</summary>
public static class DownloadSourceOrder
{
    public static IReadOnlyList<string> Order(
        IEnumerable<string> official,
        IEnumerable<string> mirrors,
        bool preferOfficial = true)
    {
        var officialList = official
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct()
            .ToList();
        var mirrorList = mirrors
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct()
            .ToList();
        return preferOfficial
            ? [.. officialList, .. mirrorList]
            : [.. mirrorList, .. officialList];
    }

    public static IReadOnlyList<string> Assets(string url, bool preferOfficial = true)
    {
        return Order(
            [url],
            [url.Replace("resources.download.minecraft.net", "bmclapi2.bangbang93.com/assets")],
            preferOfficial);
    }

    public static IReadOnlyList<string> Libraries(string url, bool preferOfficial = true)
    {
        return Order(
            [url],
            [url.Replace("libraries.minecraft.net", "bmclapi2.bangbang93.com/maven")],
            preferOfficial);
    }

    public static IReadOnlyList<string> Client(string url, bool preferOfficial = true)
    {
        return Order(
            [url],
            [
                url
                    .Replace("piston-data.mojang.com", "bmclapi2.bangbang93.com")
                    .Replace("piston-meta.mojang.com", "bmclapi2.bangbang93.com")
                    .Replace("launchermeta.mojang.com", "bmclapi2.bangbang93.com")
            ],
            preferOfficial);
    }
}