using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads <c>META-INF/fml_cache_annotation.json</c> for legacy Forge <c>@Mod</c> annotations.
/// Registered after <see cref="JarMetadataReaders.ForgeMcModInfo"/> so it supplements mods missing from <c>mcmod.info</c>.
/// </summary>
internal sealed class FmlCacheAnnotationReader : IJarMetadataReader
{
    private const string ModAnnotationName = "Lnet/minecraftforge/fml/common/Mod;";

    public string EntryPath => "META-INF/fml_cache_annotation.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        while (Json.NextProperty(ref reader))
        {
            if (Json.EnterObject(ref reader))
            {
                ReadClassEntry(ref reader, sink);
            }
        }
    }

    private static void ReadClassEntry(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        while (Json.NextProperty(ref reader))
        {
            if (!reader.ValueTextEquals("annotations"u8))
            {
                Json.SkipValue(ref reader);
                continue;
            }

            if (!Json.EnterArray(ref reader))
            {
                continue;
            }

            while (Json.NextItem(ref reader))
            {
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    ReadAnnotation(ref reader, sink);
                }
                else
                {
                    reader.Skip();
                }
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

        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("name"u8))
            {
                name = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("values"u8))
            {
                if (Json.EnterObject(ref reader))
                {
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
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        if (name != ModAnnotationName || string.IsNullOrWhiteSpace(modId))
        {
            return;
        }

        var dependencies = new List<ModDependency>();
        if (!serverSideOnly)
        {
            if (!string.IsNullOrWhiteSpace(acceptedMinecraft))
            {
                dependencies.Add(new ModDependency("minecraft", acceptedMinecraft.Trim(), DependencyKind.Required));
            }

            if (!string.IsNullOrWhiteSpace(rawDependencies))
            {
                ParseDependencies(rawDependencies, dependencies);
            }
        }

        sink.AddMod(new ModInfo
        {
            Loader = ModLoader.Forge,
            Id = modId.Trim(),
            Name = useMetadata || string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
            Version = useMetadata || string.IsNullOrWhiteSpace(version) ? null : version.Trim(),
            Dependencies = dependencies,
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
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("modid"u8))
            {
                modId = ReadAnnotationValue(ref reader);
            }
            else if (reader.ValueTextEquals("name"u8))
            {
                displayName = ReadAnnotationValue(ref reader);
            }
            else if (reader.ValueTextEquals("version"u8))
            {
                version = ReadAnnotationValue(ref reader);
            }
            else if (reader.ValueTextEquals("acceptedMinecraftVersions"u8))
            {
                acceptedMinecraft = ReadAnnotationValue(ref reader);
            }
            else if (reader.ValueTextEquals("dependencies"u8))
            {
                rawDependencies = ReadAnnotationValue(ref reader);
            }
            else if (reader.ValueTextEquals("useMetadata"u8))
            {
                useMetadata = string.Equals(ReadAnnotationValue(ref reader), "true", StringComparison.OrdinalIgnoreCase);
            }
            else if (reader.ValueTextEquals("serverSideOnly"u8))
            {
                serverSideOnly = string.Equals(ReadAnnotationValue(ref reader), "true", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }
    }

    private static string? ReadAnnotationValue(ref Utf8JsonReader reader)
    {
        if (!Json.EnterObject(ref reader))
        {
            return null;
        }

        string? result = null;
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("value"u8))
            {
                result = Json.ReadString(ref reader);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        return result;
    }

    private static void ParseDependencies(string rawDependencies, List<ModDependency> dependencies)
    {
        foreach (var rawToken in rawDependencies.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!rawToken.StartsWith("required-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var colon = rawToken.IndexOf(':');
            if (colon < 0 || colon + 1 >= rawToken.Length)
            {
                continue;
            }

            var target = rawToken[(colon + 1)..].Trim();
            var at = target.IndexOf('@');
            var modId = (at < 0 ? target : target[..at]).Trim();
            if (string.IsNullOrWhiteSpace(modId))
            {
                continue;
            }

            var versionRange = at < 0 ? null : target[(at + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(versionRange) || versionRange == "*")
            {
                versionRange = null;
            }

            dependencies.Add(new ModDependency(modId, versionRange, DependencyKind.Required));
        }
    }
}
