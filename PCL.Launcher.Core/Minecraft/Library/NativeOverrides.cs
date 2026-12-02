using PCL.Core.App;

namespace PCL;

public static partial class Libraries
{
    private const string NativeOverrideResourcePath = "Resources/lwjgl-native-overrides.json";

    private static readonly Lazy<Dictionary<string, JsonObject>> NativeOverrides =
        new(_LoadNativeOverrides);

    /// <summary>Minecraft2Shell（FreeType &lt; 2.15.0 字体远程代码执行）缓解。Mojang 修复时保持版本号不变。</summary>
    private static void _ApplyNativeLibraryOverrides(List<McLibToken> tokens, string customMcFolder)
    {
        var librariesRoot = Path.Combine(customMcFolder, "libraries");
        var vulnerable = new List<McLibToken>();
        foreach (var token in tokens)
        {
            if (token.IsLocal || !_TryGetOverride(token, out var entry, out var name))
                continue;
            if (tokens.Any(other => !ReferenceEquals(other, token) && other.OriginalName == name))
            {
                vulnerable.Add(token);
                continue;
            }

            var parts = name.Split(':');
            var classifier = parts.Length > 3 ? $"-{parts[3]}" : "";
            var localPath = McLibGet(
                $"{parts[0]}:{parts[1]}:{parts[2]}",
                customMcFolder: customMcFolder);
            localPath = localPath[..^4] + classifier + ".jar";

            var originalName = token.OriginalName;
            token.OriginalName = name;
            token.LocalPath = localPath;
            token.Url = "https://libraries.minecraft.net/"
                        + Path.GetRelativePath(librariesRoot, localPath)
                            .Replace(Path.DirectorySeparatorChar, '/');
            token.Sha1 = entry["sha1"]?.GetValue<string>();
            token.size = entry["size"]?.GetValue<long>() ?? 0L;
            LauncherCommon.Log($"[Minecraft] 已将原生库 {originalName} 替换为 {name}");
        }

        tokens.RemoveAll(vulnerable.Contains);
    }

    private static bool _TryGetOverride(McLibToken token, out JsonObject entry, out string name)
    {
        name = "";
        if (!NativeOverrides.Value.TryGetValue(token.OriginalName, out entry!))
            return false;

        // 旧版 JSON 用 natives + classifiers 声明原生库，OriginalName 只有基础坐标，
        // classifier 仅存在于文件名里，必须按它取对应条目，否则会指向不含原生库的普通 jar。
        if (token.IsNatives && entry["name"]!.GetValue<string>().Split(':').Length < 4)
        {
            var parts = token.OriginalName.Split(':');
            var prefix = $"{parts[1]}-{parts[2]}-";
            var file = Path.GetFileNameWithoutExtension(token.LocalPath);
            if (!file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || !NativeOverrides.Value.TryGetValue(
                    $"{token.OriginalName}:{file[prefix.Length..]}", out entry!))
                return false;
        }

        name = entry["name"]!.GetValue<string>();
        return true;
    }

    private static Dictionary<string, JsonObject> _LoadNativeOverrides()
    {
        var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        try
        {
            using var stream = Basics.GetResourceStream(NativeOverrideResourcePath);
            if (stream is null || JsonNode.Parse(stream)?["replacements"] is not JsonObject table)
                return result;

            foreach (var (name, value) in table)
                if (value is JsonObject entry && entry["name"] is not null)
                    result[name] = entry;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "[Minecraft] 读取原生库覆盖表失败");
        }

        return result;
    }
}
