using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.IO.Net.Http;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Updates;

public class UpdatesMinioModel(string baseUrl, string name = "Minio") : IUpdateSource
{
    private readonly string _baseUrl = baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/";
    private Dictionary<string, string>? _remoteCache;

    public string SourceName { get; } = name;

    public bool IsAvailable(UpdateTarget target)
    {
        return target.Os == UpdateOs.Windows && !string.IsNullOrWhiteSpace(_baseUrl);
    }

    public Task<UpdateRelease?> GetLatestAsync(
        UpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        _EnsureTarget(request.Target);
        return Task.Run<UpdateRelease?>(
            () => _GetLatestRelease(request.Channel, request.Target.Arch),
            cancellationToken);
    }

    public VersionAnnouncementDataModel GetAnnouncementList()
    {
        if (_remoteCache is null) _RefreshCache();

        var json = _GetRemoteInfoByName("announcement")
            ?? throw new InvalidOperationException("无法获取更新公告");
        return json.ToObject<VersionAnnouncementDataModel>()
            ?? throw new InvalidOperationException("更新公告格式无效");
    }

    private void _RefreshCache()
    {
        var content = HttpRequest
            .GetStringAsync($"{_baseUrl}apiv2/cache.json")
            .GetAwaiter()
            .GetResult();
        _remoteCache = JsonSerializer.Deserialize<Dictionary<string, string>>(
            content,
            JsonCompat.SerializerOptions);
    }

    private UpdateRelease _GetLatestRelease(ReleaseChannel channel, UpdateArch arch)
    {
        if (_remoteCache is null) _RefreshCache();

        var channelName = _GetChannelName(channel, arch);
        var json = _GetRemoteInfoByName($"updates-{channelName}", "updates/")
            ?? throw new InvalidOperationException("无法获取更新信息");
        var model = json.ToObject<MinioUpdateModel>();
        var asset = model?.Assets?.FirstOrDefault()
            ?? throw new InvalidOperationException("更新信息中没有可用文件");

        var patches = (
                from patch in asset.Patches ?? []
                select Path.GetFileName(patch)
                into fileName
                let stem = fileName.EndsWith(".patch", StringComparison.OrdinalIgnoreCase)
                    ? fileName[..^6]
                    : fileName
                let parts = stem.Split('_', 2)
                where parts.Length == 2
                select new UpdatePatch(parts[0], parts[1], [$"{_baseUrl}static/patch/{fileName}"]))
            .ToList();

        return new UpdateRelease(
            asset.Version?.Name ?? string.Empty,
            asset.Version?.Code ?? 0,
            asset.Changelog ?? string.Empty,
            [
                new UpdateArtifact(
                    UpdateArtifactKind.ZipSingleFile,
                    asset.FileName ?? "PCL.Launcher.exe",
                    asset.Downloads ?? [],
                    patches,
                    0,
                    asset.Sha256 ?? string.Empty)
            ],
            SourceName);
    }

    private JsonNode? _GetRemoteInfoByName(string name, string path = "")
    {
        var localInfoFile = Path.Combine(Paths.Temp, "Cache", "Update", $"{name}.json");
        try
        {
            if (_remoteCache is not null
                && _remoteCache.TryGetValue(name, out var hash)
                && _IsCacheValid($"{name}.json", hash))
            {
                var cached = Files.ReadAllTextOrEmpty(localInfoFile);
                if (!string.IsNullOrWhiteSpace(cached))
                    return JsonNode.Parse(
                        cached,
                        JsonCompat.NodeOptions,
                        JsonCompat.DocumentOptions);
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Update", "读取更新缓存失败");
        }

        var content = HttpRequest
            .GetStringAsync($"{_baseUrl}apiv2/{path}{name}.json")
            .GetAwaiter()
            .GetResult();
        var json = JsonNode.Parse(content, JsonCompat.NodeOptions, JsonCompat.DocumentOptions);

        var directory = Path.GetDirectoryName(localInfoFile);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        Files.WriteAllText(localInfoFile, content);
        return json;
    }

    private static bool _IsCacheValid(string path, string hash)
    {
        var cacheFile = Path.Combine(Paths.Temp, "Cache", "Update", path);
        var fileInfo = new FileInfo(cacheFile);
        return fileInfo.Exists
            && (DateTime.Now - fileInfo.LastWriteTime).TotalHours < 1
            && (Files.GetFileMd5(cacheFile) ?? "") == (hash ?? "");
    }

    private static void _EnsureTarget(UpdateTarget target)
    {
        if (target.Os != UpdateOs.Windows)
            throw new NotSupportedException("该更新源仅支持 Windows");
    }

    private static string _GetChannelName(ReleaseChannel channel, UpdateArch arch)
    {
        var main = channel switch
        {
            ReleaseChannel.Release => "sr",
            ReleaseChannel.Beta => "fr",
            _ => throw new NotSupportedException("该更新源暂不支持 Nightly 通道")
        };

        var sub = arch switch
        {
            UpdateArch.Arm64 => "arm64",
            _ => "x64"
        };

        return main + sub;
    }

    private sealed class MinioUpdateModel
    {
        [JsonPropertyName("assets")] public List<MinioUpdateAsset>? Assets { get; set; }
    }

    private sealed class MinioUpdateAsset
    {
        [JsonPropertyName("file_name")] public string? FileName { get; set; }

        [JsonPropertyName("version")] public MinioUpdateAssetVersionInfo? Version { get; set; }

        [JsonPropertyName("upd_time")] public string? UpdateTime { get; set; }

        [JsonPropertyName("downloads")] public List<string>? Downloads { get; set; }

        [JsonPropertyName("patches")] public List<string>? Patches { get; set; }

        [JsonPropertyName("sha256")] public string? Sha256 { get; set; }

        [JsonPropertyName("changelog")] public string? Changelog { get; set; }
    }

    private sealed class MinioUpdateAssetVersionInfo
    {
        [JsonPropertyName("channel")] public string? Channel { get; set; }

        [JsonPropertyName("name")] public string? Name { get; set; }

        [JsonPropertyName("code")] public int Code { get; set; }
    }
}