using System.IO.Compression;
using System.Text.Json.Serialization;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.IO.Net.Http;
using PCL.Core.Utils;
using PCL.Core.Utils.Diff;
using PCL.Network;
using PCL.Network.Loaders;

namespace PCL;

public class UpdatesMinioModel(string baseUrl, string name = "Minio") : IUpdateSource // 社区自己的更新系统格式
{
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private Dictionary<string, string>? _remoteCache;

    public string SourceName { get; set; } = name;

    public bool IsAvailable()
    {
        return !string.IsNullOrWhiteSpace(baseUrl);
    }

    public bool RefreshCache()
    {
        GetCacheAsync(true).GetAwaiter().GetResult();
        return true;
    }

    public VersionDataModel GetLatestVersion(UpdateSourceChannel channel, UpdateArch arch)
    {
        // 确定版本通道名称
        return GetChannelInfo(channel, arch);
    }

    public bool IsLatest(
        UpdateSourceChannel channel,
        UpdateArch arch,
        SemVer currentVersion,
        int currentVersionCode)
    {
        var latestVersion = GetChannelInfo(channel, arch);
        return currentVersion >= SemVer.Parse(latestVersion.VersionName);
    }

    public VersionAnnouncementDataModel GetAnnouncementList()
    {
        return GetAnnouncementListAsync().GetAwaiter().GetResult();
    }

    public async Task<VersionAnnouncementDataModel> GetAnnouncementListAsync(
        CancellationToken cancellationToken = default)
    {
        var data = await GetRemoteInfoByNameAsync("announcement", "", cancellationToken)
            .ConfigureAwait(false);
        var deJsonData = data.ToObject<VersionAnnouncementDataModel>();
        return deJsonData
            ?? throw new NullReferenceException("Can not get remote announcement info!");
    }

    public List<Loading.LoaderBase> GetDownloadLoader(
        UpdateSourceChannel channel,
        UpdateArch arch,
        string output)
    {
        GetCacheAsync(false).GetAwaiter().GetResult();
        var loaders = new List<Loading.LoaderBase>();
        var patchUpdate = true;
        var tempPath =
            Path.Combine(LauncherPaths.Temp, "Cache", "Update", "Download")
            + Path.DirectorySeparatorChar;
        loaders.Add(
            new Loading.LoaderTask<int, List<DownloadFile>>(
                Lang.Text("Update.Task.GetVersionInfo"),
                load =>
                {
                    var channelName = GetChannelName(channel, arch);
                    var deJsonData = ReadAsset(
                        GetRemoteInfoByName($"updates-{channelName}", "updates/"));
                    if (deJsonData is null)
                        throw new Exception("No assets can download!");
                    var selfSha256 = Files.GetFileSha256(Basics.ExecutablePath);
                    var remoteUpdSha256 = deJsonData.Sha256;
                    var patchFileName = $"{selfSha256}_{remoteUpdSha256}.patch";
                    if (deJsonData.Patches.Contains(patchFileName))
                    {
                        patchUpdate = true;
                        tempPath += patchFileName;
                        load.output =
                        [
                            new DownloadFile(
                                [
                                    $"{baseUrl}static/patch/{patchFileName}"
                                ],
                                tempPath)
                        ];
                    }
                    else
                    {
                        patchUpdate = false;

                        tempPath += $"{deJsonData.Sha256}.bin";
                        load.output =
                            [new DownloadFile(RandomUtils.Shuffle(deJsonData.Downloads), tempPath)];
                    }
                }));
        loaders.Add(
            new LoaderDownload(Lang.Text("Update.Task.DownloadFile"), [])
            {
                DisplayNameFactory = () => Lang.Text("Update.Task.DownloadFile")
            });
        loaders.Add(
            new Loading.LoaderTask<string, int>(
                Lang.Text("Update.Task.ApplyFile"),
                _ =>
                {
                    if (patchUpdate)
                    {
                        var diff = new BsDiff();
                        var newFile = diff
                            .ApplyAsync(
                                Files.ReadAllBytesOrEmpty(Basics.ExecutablePath),
                                Files.ReadAllBytesOrEmpty(tempPath))
                            .GetAwaiter()
                            .GetResult();
                        Files.WriteAllBytes(output, newFile);
                    }
                    else
                    {
                        using var fs = new FileStream(
                            tempPath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.Read);
                        using var zip = new ZipArchive(fs);
                        // 尝试找到目标条目
                        var entry = zip.Entries
                                .FirstOrDefault(x =>
                                    x.Name.Contains(
                                        "Plain Craft Launcher Community Edition.exe"))
                            ?? zip
                                .Entries
                                .FirstOrDefault(x => x.Name.Contains("Plain Craft Launcher"));

                        entry ??= zip.Entries
                            .FirstOrDefault(x => x.Name.Contains("Launcher"));

                        entry ??= zip.Entries
                            .FirstOrDefault(x => x.Name.Contains(".exe"));

                        if (entry is null)
                            throw new Exception(Lang.Text("Update.Error.FileNotFound"));

                        // 解压到指定文件（覆盖已存在文件）
                        entry.ExtractToFile(output, true);
                    }
                })
            {
                DisplayNameFactory = () => Lang.Text("Update.Task.ApplyFile")
            });
        return loaders;
    }

    private async Task<Dictionary<string, string>> GetCacheAsync(
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && _remoteCache is not null)
                return _remoteCache;

            var content = await Requester
                .FetchStringAsync(
                    $"{baseUrl}apiv2/cache.json",
                    RequestParam.WithRetry,
                    cancellationToken)
                .ConfigureAwait(false);
            _remoteCache = LauncherCommon.GetJson(content).ToObject<Dictionary<string, string>>()
                ?? throw new InvalidDataException();
            return _remoteCache;
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    private VersionDataModel GetChannelInfo(UpdateSourceChannel channel, UpdateArch arch)
    {
        var channelName = GetChannelName(channel, arch);
        var deJsonData = ReadAsset(GetRemoteInfoByName($"updates-{channelName}", "updates/"));
        if (deJsonData is null)
            throw new NullReferenceException("Can not get remote update info!");
        return new VersionDataModel
        {
            VersionName = deJsonData.Version.Name,
            VersionCode = deJsonData.Version.Code,
            Sha256 = deJsonData.Sha256,
            Source = SourceName,
            Changelog = deJsonData.Changelog
        };
    }

    internal static MinioUpdateAsset? ReadAsset(JsonNode data)
    {
        return data.ToObject<MinioUpdateModel>()?.Assets?.FirstOrDefault();
    }

    private JsonNode GetRemoteInfoByName(string name, string path)
    {
        return GetRemoteInfoByNameAsync(name, path, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }

    private async Task<JsonNode> GetRemoteInfoByNameAsync(
        string name,
        string path,
        CancellationToken cancellationToken)
    {
        var cache = await GetCacheAsync(false, cancellationToken).ConfigureAwait(false);
        var localInfoFile = Path.Combine(LauncherPaths.Temp, "Cache", "Update", $"{name}.json");
        if (IsCacheValid($"{name}.json", cache[name]))
            return LauncherCommon.GetJson(Files.ReadAllTextOrEmpty(localInfoFile));

        using var response = await HttpRequest
            .Create($"{baseUrl}apiv2/{path}{name}.json")
            .SendAsync(cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var content = await response.AsStringAsync(cancellationToken).ConfigureAwait(false);
        var jsonData = LauncherCommon.GetJson(content);
        Files.WriteAllText(localInfoFile, content);
        return jsonData;
    }

    /// <summary>缓存是否有效</summary>
    /// <param name="path"></param>
    /// <param name="hash"></param>
    /// <returns></returns>
    private static bool IsCacheValid(string path, string hash)
    {
        var cacheFile = Path.Combine(LauncherPaths.Temp, "Cache", "Update", path);
        var fileInfo = new FileInfo(cacheFile);
        return fileInfo.Exists
            && (DateTime.Now - fileInfo.LastWriteTime).TotalHours < 1
            && (Files.GetFileMd5(cacheFile) ?? "") == (hash ?? "");
    }

    private static string GetChannelName(UpdateSourceChannel channel, UpdateArch arch)
    {
        var channelName = string.Empty;
        channelName += channel switch
        {
            UpdateSourceChannel.Stable => "sr",
            UpdateSourceChannel.Beta => "fr",
            _ => "sr"
        };

        channelName += arch switch
        {
            UpdateArch.X64 => "x64",
            UpdateArch.Arm64 => "arm64",
            _ => "x64"
        };

        return channelName;
    }

    private class MinioUpdateModel
    {
        [JsonPropertyName("assets")] public List<MinioUpdateAsset> Assets { get; init; } = [];
    }

    internal sealed class MinioUpdateAsset
    {
        [JsonPropertyName("file_name")] public string FileName { get; set; } = null!;

        [JsonPropertyName("version")] public MinioUpdateAssetVersionInfo Version { get; init; } = null!;

        [JsonPropertyName("upd_time")] public string UpdTime { get; set; } = null!;

        [JsonPropertyName("downloads")] public List<string> Downloads { get; init; } = [];

        [JsonPropertyName("patches")] public List<string> Patches { get; init; } = [];

        [JsonPropertyName("sha256")] public string Sha256 { get; init; } = null!;

        [JsonPropertyName("changelog")] public string Changelog { get; init; } = null!;
    }

    internal sealed class MinioUpdateAssetVersionInfo
    {
        [JsonPropertyName("channel")] public string Channel { get; set; } = null!;

        [JsonPropertyName("name")] public string Name { get; init; } = null!;

        [JsonPropertyName("code")] public int Code { get; set; }
    }
}