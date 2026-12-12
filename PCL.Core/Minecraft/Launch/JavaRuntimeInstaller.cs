using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.IO.Download;
using PCL.Core.IO.Net;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Launch;

/// <summary>下载并安装 Mojang Java Runtime。</summary>
public sealed class JavaRuntimeInstaller(
    IDownloadService? downloadService = null,
    string? runtimeRoot = null)
{
    private static readonly HashSet<string> _IgnoredHashes =
    [
        "12976a6c2b227cbac58969c1455444596c894656",
        "c80e4bab46e34d02826eab226a4441d0970f2aba",
        "84d2102ad171863db04e7ee22a259d1f6c5de4a5"
    ];

    private readonly IDownloadService _download = downloadService ?? new DownloadService();
    private readonly string _runtimeRoot = runtimeRoot ?? Paths.JavaRuntime;

    public async Task<string?> InstallAsync(
        string component,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var javaPlatform = ApplicationRuntime.GetService<IJavaPlatformInfo>()
            ?? throw new InvalidOperationException("Java 平台信息未初始化");
        var runtimeKey = javaPlatform.JavaRuntimePlatformKey;

        var allJson = await _FetchRuntimeIndexAsync(cancellationToken).ConfigureAwait(false);
        if (allJson[runtimeKey] is not JsonObject platform)
            throw new InvalidOperationException($"Java 运行时索引缺少平台：{runtimeKey}");

        var match = platform.FirstOrDefault(pair =>
            pair.Key.Equals(component, StringComparison.OrdinalIgnoreCase)
            || (pair.Value is JsonArray { Count: > 0 } arr
                && arr[0]?["version"]?["name"]?.ToString() is { } verName
                && verName.StartsWith(component, StringComparison.OrdinalIgnoreCase)));

        if (match is not { Key: { } matchedKey, Value: JsonArray and [var entry, ..] })
            throw new InvalidOperationException(
                match.Key is null
                    ? $"未找到 Java 运行时：{component}"
                    : $"Java 运行时没有可用条目：{component}");

        var manifestUrl = entry?["manifest"]?["url"]?.ToString()
            ?? throw new InvalidOperationException("Java 运行时缺少 manifest 地址");

        var targetName = entry["version"]?["name"]?.ToString() ?? matchedKey;

        var manifest = await FetchMetadataAsync(
                manifestUrl,
                "清单",
                _FetchJsonAsync,
                cancellationToken)
            .ConfigureAwait(false);
        if (manifest["files"] is not JsonObject files)
            throw new InvalidOperationException("Java 运行时 manifest 缺少 files");

        return await InstallFilesAsync(
                targetName,
                files,
                javaPlatform.MakeExecutable,
                progress,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<string> InstallFilesAsync(
        string targetName,
        JsonObject files,
        Action<string> makeExecutable,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (!Files.IsSafeRelativePath(targetName)
            || targetName.Contains('/')
            || targetName.Contains('\\'))
            throw new InvalidDataException($"无效的 Java 运行时目录名：{targetName}");

        var root = Path.GetFullPath(_runtimeRoot);
        var baseDirectory = Path.Combine(root, targetName);
        var staging = Path.Combine(
            Directory.GetParent(root)!.FullName,
            $".pcl-runtime-{Guid.NewGuid():N}");

        var executablePaths = new List<string>();
        foreach (var (relativePath, node) in files)
        {
            if (!bool.TryParse(node?["executable"]?.ToString(), out var executable)
                || !executable)
                continue;
            var path = Path.GetFullPath(Path.Combine(baseDirectory, relativePath));
            if (Files.IsPathWithinDirectory(path, baseDirectory))
                executablePaths.Add(path);
        }

        List<DownloadRequest> tasks =
        [
            ..
            from pair in files
            let raw = pair.Value?["downloads"]?["raw"]
            where raw is not null
            let sha1 = raw["sha1"]?.ToString()
            let url = raw["url"]?.ToString()
            where sha1 is { Length: > 0 }
                && !_IgnoredHashes.Contains(sha1)
                && url is { Length: > 0 }
            let path = Path.GetFullPath(Path.Combine(baseDirectory, pair.Key))
            where Files.IsPathWithinDirectory(path, baseDirectory)
            let size = long.TryParse(raw["size"]?.ToString(), out var parsed) ? parsed : -1L
            let expectation = new FileExpectation(size, sha1)
            where !expectation.IsSatisfied(path)
            let mirror = url.Replace(
                "piston-data.mojang.com",
                "bmclapi2.bangbang93.com")
            select new DownloadRequest(
                path,
                mirror == url ? [url] : [url, mirror],
                expectation)
        ];

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var completed = 0;
            await Parallel
                .ForEachAsync(
                    tasks.DistinctBy(request => request.LocalPath),
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = 8,
                        CancellationToken = cancellationToken
                    },
                    async (request, token) =>
                    {
                        var result =
                            await _download
                                .DownloadAsync(
                                    request with
                                    {
                                        LocalPath = StagedPath(request.LocalPath)
                                    },
                                    null,
                                    token)
                                .ConfigureAwait(false);
                        if (!result.Success)
                            throw new InvalidOperationException(
                                $"Java 运行时文件下载失败：{request.LocalPath}",
                                result.Error);
                        progress?.Report(
                            (double)Interlocked.Increment(ref completed) / tasks.Count);
                    })
                .ConfigureAwait(false);

            foreach (var path in executablePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var staged = StagedPath(path);
                makeExecutable(File.Exists(staged) ? staged : path);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (tasks.Count > 0)
            {
                Directory.CreateDirectory(root);
                if (!Directory.Exists(baseDirectory))
                    Directory.Move(staging, baseDirectory);
                else
                    foreach (var path in tasks.Select(task => task.LocalPath).Distinct())
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        File.Move(StagedPath(path), path, true);
                    }
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogWrapper.Warn(ex, "Java", $"清理 Java 运行时临时目录失败：{staging}");
            }
        }

        progress?.Report(1d);
        return baseDirectory;

        string StagedPath(string path)
        {
            return Path.Combine(staging, Path.GetRelativePath(baseDirectory, path));
        }
    }

    private static Task<JsonObject> _FetchRuntimeIndexAsync(CancellationToken cancellationToken)
    {
        return FetchMetadataAsync(
            "https://piston-meta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json",
            "索引",
            _FetchJsonAsync,
            cancellationToken);
    }

    internal static async Task<JsonObject> FetchMetadataAsync(
        string url,
        string kind,
        Func<string, CancellationToken, Task<JsonObject>> fetch,
        CancellationToken cancellationToken)
    {
        var mirror = url.Replace("piston-meta.mojang.com", "bmclapi2.bangbang93.com");
        Exception? last = null;
        foreach (
            var candidate in mirror == url
                ? new[]
                {
                    url
                }
                : new[]
                {
                    url,
                    mirror
                })
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await fetch(candidate, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                last = ex;
                LogWrapper.Warn(ex, "Java", $"获取 Java 运行时{kind}失败：{candidate}");
            }
        }

        throw new InvalidOperationException($"无法获取 Java 运行时{kind}", last);
    }

    private static async Task<JsonObject> _FetchJsonAsync(
        string url,
        CancellationToken cancellationToken)
    {
        return JsonCompat.ParseNode(
                await NetworkService
                    .GetClient()
                    .GetStringAsync(url, cancellationToken)
                    .ConfigureAwait(false)) as JsonObject
            ?? throw new InvalidOperationException($"JSON 顶层不是对象：{url}");
    }
}