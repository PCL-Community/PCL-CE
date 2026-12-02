using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.IO.Net.Http;
using PCL.Core.Utils;

namespace PCL.Core.Updates;

public class UpdatesMirrorChyanModel : IUpdateSource
{
    private const string MirrorChyanBaseUrl =
        "https://mirrorchyan.com/api/resources/{cid}/latest?cdk={cdk}&os=win&arch={arch}&channel={channel}";

    private const string MyCid = "PCL2-CE";

    public string SourceName { get; } = "MirrorChyan";

    public bool IsAvailable(UpdateTarget target)
    {
        return target.Os == UpdateOs.Windows
            && !string.IsNullOrWhiteSpace(Config.Update.MirrorChyanKey);
    }

    public Task<UpdateRelease?> GetLatestAsync(
        UpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Target.Os != UpdateOs.Windows)
            throw new NotSupportedException("MirrorChyan 仅支持 Windows");

        return Task.Run<UpdateRelease?>(
            () => _GetLatestRelease(request.Channel, request.Target.Arch),
            cancellationToken);
    }

    private UpdateRelease _GetLatestRelease(ReleaseChannel channel, UpdateArch arch)
    {
        string content;
        try
        {
            content = HttpRequest
                .GetStringAsync(_GetUrl(channel, arch))
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
            // 不把带 CDK 的请求 URL 放进异常消息或日志。
            throw new InvalidOperationException("MirrorChyan 请求失败");
        }

        var root = JsonNode.Parse(content, JsonCompat.NodeOptions, JsonCompat.DocumentOptions)
                as JsonObject
            ?? throw new InvalidOperationException("MirrorChyan 返回了无效 JSON");

        if ((int?)root["code"] is not 0)
            throw new InvalidOperationException("MirrorChyan 获取数据不成功");

        var data = root["data"] as JsonObject
            ?? throw new InvalidOperationException("MirrorChyan 返回数据为空");
        var url = data["url"]?.ToString();
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("MirrorChyan 下载源不可用");

        var versionName = data["version_name"]?.ToString() ?? string.Empty;
        var versionCode = (int?)data["version_number"] ?? 0;
        var sha256 = data["sha256"]?.ToString() ?? string.Empty;

        return new UpdateRelease(
            versionName,
            versionCode,
            data["release_note"]?.ToString() ?? string.Empty,
            [
                new UpdateArtifact(
                    UpdateArtifactKind.SingleFile,
                    "PCL.Launcher.exe",
                    [url],
                    [],
                    0,
                    sha256)
            ],
            SourceName);
    }

    private static string _GetUrl(ReleaseChannel channel, UpdateArch arch)
    {
        var channelName = channel switch
        {
            ReleaseChannel.Release => "stable",
            ReleaseChannel.Beta => "beta",
            _ => throw new NotSupportedException("MirrorChyan 暂不支持 Nightly 通道")
        };

        return MirrorChyanBaseUrl
            .Replace("{cid}", MyCid)
            .Replace("{cdk}", Config.Update.MirrorChyanKey)
            .Replace("{arch}", arch.ToString())
            .Replace("{channel}", channelName);
    }
}