using System.Text.Json.Serialization;

namespace PCL;

public class VersionAnnouncementDataModel
{
    [JsonPropertyName("content")] public List<VersionAnnouncementContentModel> Content { get; set; } = [];
}

public class VersionAnnouncementContentModel
{
    [JsonPropertyName("title")] public string Title { get; set; } = null!;

    [JsonPropertyName("detail")] public string Detail { get; set; } = null!;

    [JsonPropertyName("id")] public string Id { get; set; } = null!;

    [JsonPropertyName("date")] public string Date { get; set; } = null!;

    [JsonPropertyName("btn1")] public AnnouncementBtnInfoModel? Btn1 { get; set; }

    [JsonPropertyName("btn2")] public AnnouncementBtnInfoModel? Btn2 { get; set; }
}

public class AnnouncementBtnInfoModel
{
    [JsonPropertyName("text")] public string Text { get; set; } = null!;

    [JsonPropertyName("command")] public string Command { get; set; } = null!;

    [JsonPropertyName("command_paramter")] public string CommandParameter { get; set; } = null!;
}