using System.Text.Json;
using System.Text.RegularExpressions;
using PCL.Core.Logging;

namespace PCL.Views.Pages.Homepage;

public enum HomepagePresetKind
{
    Trivia,
    Remote,
    NewsFeed,
    Announcements
}

public sealed record HomepagePreset(
    string Id,
    string NameKey,
    HomepagePresetKind Kind,
    string? Url = null);

public sealed partial class HomepagePresetCatalog
{
    private static readonly Lazy<HomepagePresetCatalog> Embedded = new(LoadEmbedded);
    private readonly Dictionary<string, HomepagePreset> _byId;

    private HomepagePresetCatalog(
        string defaultId,
        HomepagePreset[] presets,
        Dictionary<string, HomepagePreset> byId)
    {
        DefaultId = defaultId;
        Presets = Array.AsReadOnly(presets);
        _byId = byId;
    }

    public static HomepagePresetCatalog Current => Embedded.Value;

    public string DefaultId { get; }

    public IReadOnlyList<HomepagePreset> Presets { get; }

    public HomepagePreset? Find(string? id)
    {
        return _byId.GetValueOrDefault(string.IsNullOrEmpty(id) ? DefaultId : id);
    }

    private static HomepagePresetCatalog LoadEmbedded()
    {
        try
        {
            using var stream = typeof(HomepagePresetCatalog).Assembly.GetManifestResourceStream(
                    "PCL.Resources.homepage-presets.json")
                ?? throw new InvalidDataException("找不到内嵌主页预设清单");
            return Load(stream);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            LogWrapper.Error(ex, "Launch", "读取主页预设清单失败");
            return new HomepagePresetCatalog("", [], []);
        }
    }

    public static HomepagePresetCatalog Load(Stream stream)
    {
        using var document = JsonDocument.Parse(
            stream,
            new JsonDocumentOptions
            {
                AllowDuplicateProperties = false
            });
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Null)
            throw new InvalidDataException("主页预设清单为空");
        if (root.ValueKind != JsonValueKind.Object
            || root.GetPropertyCount() != 2
            || !root.TryGetProperty("presets", out var list)
            || list.ValueKind != JsonValueKind.Array)
            throw new JsonException();

        var defaultId = ReadString(root, "defaultId");
        var presets = new HomepagePreset[list.GetArrayLength()];
        var byId = new Dictionary<string, HomepagePreset>(presets.Length, StringComparer.Ordinal);
        var index = 0;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Null)
                throw new InvalidDataException($"主页预设 presets[{index}] 的 ID 无效");
            var preset = ReadPreset(item);
            if (!IdPattern().IsMatch(preset.Id))
                throw new InvalidDataException($"主页预设 presets[{index}] 的 ID 无效");
            if (!byId.TryAdd(preset.Id, preset))
                throw new InvalidDataException($"主页预设 ID 重复：{preset.Id}");
            if (string.IsNullOrWhiteSpace(preset.NameKey))
                throw new InvalidDataException($"主页预设 {preset.Id} 缺少名称资源键");

            if (preset.Kind == HomepagePresetKind.Remote)
            {
                if (!Uri.TryCreate(preset.Url, UriKind.Absolute, out var uri)
                    || uri.Scheme != Uri.UriSchemeHttps
                    || uri.UserInfo.Length != 0)
                    throw new InvalidDataException($"主页预设 {preset.Id} 的地址无效");
            }
            else if (preset.Url is not null)
            {
                throw new InvalidDataException($"内置主页 {preset.Id} 不能指定地址");
            }

            presets[index++] = preset;
        }

        return !byId.ContainsKey(defaultId)
            ? throw new InvalidDataException($"找不到默认主页预设：{defaultId}")
            : new HomepagePresetCatalog(defaultId, presets, byId);
    }

    private static HomepagePreset ReadPreset(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
            throw new JsonException();
        var hasUrl = item.TryGetProperty("url", out var url);
        if (item.GetPropertyCount() != (hasUrl ? 4 : 3)
            || (hasUrl && url.ValueKind is not (JsonValueKind.Null or JsonValueKind.String)))
            throw new JsonException();

        var kind = ReadString(item, "kind").Trim();
        return new HomepagePreset(
            ReadString(item, "id"),
            ReadString(item, "nameKey"),
            kind switch
            {
                _ when kind.Equals("trivia", StringComparison.OrdinalIgnoreCase) =>
                    HomepagePresetKind.Trivia,
                _ when kind.Equals("remote", StringComparison.OrdinalIgnoreCase) =>
                    HomepagePresetKind.Remote,
                _ when kind.Equals("newsFeed", StringComparison.OrdinalIgnoreCase) =>
                    HomepagePresetKind.NewsFeed,
                _ when kind.Equals("announcements", StringComparison.OrdinalIgnoreCase) =>
                    HomepagePresetKind.Announcements,
                _ => throw new JsonException()
            },
            hasUrl ? url.GetString() : null);
    }

    private static string ReadString(JsonElement item, string key)
    {
        return item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new JsonException();
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9]*(-[a-z0-9]+)*\z")]
    private static partial Regex IdPattern();
}