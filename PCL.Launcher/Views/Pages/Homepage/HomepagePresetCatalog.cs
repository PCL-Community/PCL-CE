using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter<HomepagePresetKind>(JsonNamingPolicy.CamelCase, false)
        }
    };

    private static readonly Lazy<HomepagePresetCatalog> Embedded = new(LoadEmbedded);
    private readonly FrozenDictionary<string, HomepagePreset> _byId;

    private HomepagePresetCatalog(string defaultId, HomepagePreset[] presets)
    {
        DefaultId = defaultId;
        Presets = Array.AsReadOnly(presets);
        _byId = presets.ToFrozenDictionary(p => p.Id, StringComparer.Ordinal);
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
            return new HomepagePresetCatalog("", []);
        }
    }

    public static HomepagePresetCatalog Load(Stream stream)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(stream, Options)
            ?? throw new InvalidDataException("主页预设清单为空");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (index, preset) in manifest.Presets.Index())
        {
            if (preset is null || !IdPattern().IsMatch(preset.Id))
                throw new InvalidDataException($"主页预设 presets[{index}] 的 ID 无效");
            if (!ids.Add(preset.Id))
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
        }

        return !ids.Contains(manifest.DefaultId)
            ? throw new InvalidDataException($"找不到默认主页预设：{manifest.DefaultId}")
            : new HomepagePresetCatalog(manifest.DefaultId, manifest.Presets);
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9]*(-[a-z0-9]+)*\z")]
    private static partial Regex IdPattern();

    private sealed record Manifest(string DefaultId, HomepagePreset[] Presets);
}