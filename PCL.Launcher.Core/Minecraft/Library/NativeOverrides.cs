using PCL.Core.App;

namespace PCL;

public static partial class Libraries
{
    private const string NativeOverrideResourcePath = "Resources/lwjgl-native-overrides.json";

    private static readonly Lazy<Dictionary<string, JsonObject>> NativeOverrides =
        new(_LoadNativeOverrides);

    private static void _ApplyNativeLibraryOverrides(
        List<McLibToken> tokens,
        string customMcFolder,
        McInstance? instance)
    {
        var requireExistingFile = instance is not null
                                  && (ShouldIgnoreFileCheck(instance) || RestrictedFeatures.IsRestricted);

        ApplyNativeLibraryOverrides(tokens, customMcFolder, requireExistingFile, NativeOverrides.Value);
    }

    internal static void ApplyNativeLibraryOverrides(
        List<McLibToken> tokens,
        string customMcFolder,
        bool requireExistingFile,
        IReadOnlyDictionary<string, JsonObject> overrides)
    {
        var librariesRoot = Path.Combine(customMcFolder, "libraries");
        foreach (var token in tokens)
        {
            if (token.IsLocal || !overrides.TryGetValue(token.OriginalName, out var entry))
                continue;

            try
            {
                var name = entry["name"]!.GetValue<string>();
                if (tokens.Any(other => other.OriginalName == name))
                    continue;

                var parts = name.Split(':');
                var classifier = parts.Length > 3 ? parts[3] : null;
                var localPath = McLibGet($"{parts[0]}:{parts[1]}:{parts[2]}", customMcFolder: customMcFolder);
                if (classifier is not null)
                    localPath = localPath.Replace(".jar", $"-{classifier}.jar");
                if (requireExistingFile && !File.Exists(localPath))
                    continue;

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
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"[Minecraft] 替换原生库 {token.OriginalName} 失败");
            }
        }
    }

    /// <summary>读取覆盖表。格式：<c>{"replacements": {"旧坐标": {"name": "修复坐标", "sha1": "...", "size": 1}}}</c>。</summary>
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
