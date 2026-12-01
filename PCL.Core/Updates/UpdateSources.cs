using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Updates;

public interface IUpdateSource
{
    string SourceName { get; }

    bool IsAvailable(UpdateTarget target);

    Task<UpdateRelease?> GetLatestAsync(
        UpdateRequest request,
        CancellationToken cancellationToken = default);
}

public static class UpdateSources
{
    private const string PysioBaseUrl = "https://s3.pysio.online/pcl2-ce/";
    private const string NaidsBaseUrl = "https://staticassets.naids.com/resources/pclce/";

    private const string GitHubBaseUrl =
        "https://github.com/PCL-Community/PCL2_CE_Server/raw/main/";

    public static IUpdateSource? Create(UpdateTarget target)
    {
        if (target.Os == UpdateOs.Windows)
            return _CreateWindowsSource();

        // TODO: APIv3 的 endpoint、manifest schema、artifact 选择和签名规则尚未确定。
        return null;
    }

    public static bool HasSource(UpdateTarget target)
    {
        return Create(target) is not null;
    }

    public static VersionAnnouncementDataModel GetAnnouncementList()
    {
        Exception? lastError = null;
        foreach (var source in new[]
                 {
                     new UpdatesMinioModel(PysioBaseUrl, "Pysio"),
                     new UpdatesMinioModel(NaidsBaseUrl, "Naids")
                 })
            try
            {
                return source.GetAnnouncementList();
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

        throw new InvalidOperationException("所有公告源都无法获取公告", lastError);
    }

    private static IUpdateSource _CreateWindowsSource()
    {
        return new UpdatesWrapperModel(
        [
            new UpdatesMirrorChyanModel(),
            new UpdatesRandomModel(
            [
                new UpdatesMinioModel(PysioBaseUrl, "Pysio"),
                new UpdatesMinioModel(NaidsBaseUrl, "Naids")
            ]),
            new UpdatesMinioModel(GitHubBaseUrl, "GitHub")
        ]);
    }
}

public class VersionAnnouncementDataModel
{
    [JsonPropertyName("content")]
    public List<VersionAnnouncementContentModel> Content { get; set; } = [];
}

public class VersionAnnouncementContentModel
{
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;

    [JsonPropertyName("detail")] public string Detail { get; set; } = string.Empty;

    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("date")] public string Date { get; set; } = string.Empty;

    [JsonPropertyName("btn1")] public AnnouncementBtnInfoModel? Btn1 { get; set; }

    [JsonPropertyName("btn2")] public AnnouncementBtnInfoModel? Btn2 { get; set; }
}

public class AnnouncementBtnInfoModel
{
    [JsonPropertyName("text")] public string Text { get; set; } = string.Empty;

    [JsonPropertyName("command")] public string Command { get; set; } = string.Empty;

    [JsonPropertyName("command_paramter")]
    public string CommandParameter { get; set; } = string.Empty;
}