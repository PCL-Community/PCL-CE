using System.Text;
using McModInfo.Parser;

namespace PCL;

/// <summary>
/// 读取旧版 Forge 的 <c>META-INF/fml_cache_annotation.json</c> 中的 <c>@Mod</c> 注解信息。
/// 注册在 <see cref="JarMetadataReaders.ForgeMcModInfo"/> 之后，仅在 <c>mcmod.info</c> 缺失或未覆盖对应模组时作为补充。
/// </summary>
internal sealed class FmlCacheAnnotationReader : IJarMetadataReader
{
    private const string ModAnnotationName = "Lnet/minecraftforge/fml/common/Mod;";

    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public string EntryPath => "META-INF/fml_cache_annotation.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var utf8 = content.StartsWith(Encoding.UTF8.Preamble) ? content[3..] : content;
        var reader = new Utf8JsonReader(utf8, ReaderOptions);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            return;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            reader.Read();
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            ReadClassEntry(ref reader, sink);
        }
    }

    private static void ReadClassEntry(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (!reader.ValueTextEquals("annotations"u8))
            {
                reader.Read();
                reader.Skip();
                continue;
            }

            reader.Read();
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                reader.Skip();
                continue;
            }

            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType == JsonTokenType.StartObject)
                    ReadAnnotation(ref reader, sink);
                else
                    reader.Skip();
            }
        }
    }

    private static void ReadAnnotation(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        string? name = null;
        string? modId = null;
        string? displayName = null;
        string? version = null;
        string? acceptedMinecraft = null;
        string? rawDependencies = null;
        var useMetadata = false;
        var serverSideOnly = false;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("name"u8))
            {
                reader.Read();
                name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    reader.Skip();
            }
            else if (reader.ValueTextEquals("values"u8))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartObject)
                {
                    reader.Skip();
                    continue;
                }

                ReadValues(
                    ref reader,
                    ref modId,
                    ref displayName,
                    ref version,
                    ref acceptedMinecraft,
                    ref rawDependencies,
                    ref useMetadata,
                    ref serverSideOnly);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        if (name != ModAnnotationName || string.IsNullOrWhiteSpace(modId))
            return;

        var dependencies = new List<ModDependency>();
        if (!serverSideOnly)
        {
            if (!string.IsNullOrWhiteSpace(acceptedMinecraft))
                dependencies.Add(new ModDependency("minecraft", acceptedMinecraft.Trim(), DependencyKind.Required));

            if (!string.IsNullOrWhiteSpace(rawDependencies))
                ParseDependencies(rawDependencies, dependencies);
        }

        sink.AddMod(new ModInfo
        {
            Loader = ModLoader.Forge,
            Id = modId.Trim(),
            Name = useMetadata || string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
            Version = useMetadata || string.IsNullOrWhiteSpace(version) ? null : version.Trim(),
            Dependencies = dependencies
        });
    }

    private static void ReadValues(
        ref Utf8JsonReader reader,
        ref string? modId,
        ref string? displayName,
        ref string? version,
        ref string? acceptedMinecraft,
        ref string? rawDependencies,
        ref bool useMetadata,
        ref bool serverSideOnly)
    {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("modid"u8))
                modId = ReadAnnotationValue(ref reader);
            else if (reader.ValueTextEquals("name"u8))
                displayName = ReadAnnotationValue(ref reader);
            else if (reader.ValueTextEquals("version"u8))
                version = ReadAnnotationValue(ref reader);
            else if (reader.ValueTextEquals("acceptedMinecraftVersions"u8))
                acceptedMinecraft = ReadAnnotationValue(ref reader);
            else if (reader.ValueTextEquals("dependencies"u8))
                rawDependencies = ReadAnnotationValue(ref reader);
            else if (reader.ValueTextEquals("useMetadata"u8))
                useMetadata = string.Equals(ReadAnnotationValue(ref reader), "true", StringComparison.OrdinalIgnoreCase);
            else if (reader.ValueTextEquals("serverSideOnly"u8))
                serverSideOnly = string.Equals(ReadAnnotationValue(ref reader), "true", StringComparison.OrdinalIgnoreCase);
            else
            {
                reader.Read();
                reader.Skip();
            }
        }
    }

    private static string? ReadAnnotationValue(ref Utf8JsonReader reader)
    {
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return null;
        }

        string? result = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isValue = reader.ValueTextEquals("value"u8);
            reader.Read();
            if (!isValue)
            {
                reader.Skip();
                continue;
            }

            result = reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.True => "true",
                JsonTokenType.False => "false",
                JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
                _ => SkipAndReturnNull(ref reader)
            };
        }

        return result;

        static string? SkipAndReturnNull(ref Utf8JsonReader reader)
        {
            reader.Skip();
            return null;
        }
    }

    private static void ParseDependencies(string rawDependencies, List<ModDependency> dependencies)
    {
        foreach (var rawToken in rawDependencies.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!rawToken.StartsWith("required-", StringComparison.OrdinalIgnoreCase))
                continue;

            var colon = rawToken.IndexOf(':');
            if (colon < 0 || colon + 1 >= rawToken.Length)
                continue;

            var target = rawToken[(colon + 1)..].Trim();
            var at = target.IndexOf('@');
            var modId = (at < 0 ? target : target[..at]).Trim();
            if (string.IsNullOrWhiteSpace(modId))
                continue;

            var versionRange = at < 0 ? null : target[(at + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(versionRange) || versionRange == "*")
                versionRange = null;

            dependencies.Add(new ModDependency(modId, versionRange, DependencyKind.Required));
        }
    }
}
