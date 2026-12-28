using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads <c>fabric.mod.json</c>: the mod (as <see cref="ModLoader.Fabric"/>, <see cref="ModLoader.LegacyFabric"/>,
/// or both when its Minecraft range spans both eras) and the <c>jars[].file</c> Jar-in-Jar declarations.
/// </summary>
internal sealed class FabricModJsonReader : IJarMetadataReader
{
    public string EntryPath => "fabric.mod.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        string? id = null, version = null, name = null, description = null, url = null, icon = null;
        List<string> authors = [], provides = [];
        List<ModDependency> dependencies = [];
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("id"u8))
            {
                id = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("version"u8))
            {
                version = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("name"u8))
            {
                name = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("description"u8))
            {
                description = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("authors"u8))
            {
                authors = Json.ReadPeople(ref reader);
            }
            else if (reader.ValueTextEquals("contact"u8))
            {
                url = ReadHomepage(ref reader);
            }
            else if (reader.ValueTextEquals("icon"u8))
            {
                icon = Json.ReadIconPath(ref reader);
            }
            else if (reader.ValueTextEquals("provides"u8))
            {
                provides = Json.ReadStrings(ref reader);
            }
            else if (reader.ValueTextEquals("jars"u8))
            {
                ReadJars(ref reader, sink);
            }
            else if (DependencyKindOf(ref reader) is { } kind)
            {
                ReadDependencies(ref reader, kind, dependencies);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        if (id is null)
        {
            return;
        }

        var mod = new ModInfo
        {
            Loader = ModLoader.Fabric,
            Id = id,
            Version = version,
            Name = name,
            Description = description,
            Authors = authors,
            Url = url,
            IconPath = icon,
            Dependencies = dependencies,
            Provides = provides,
        };
        var (legacy, modern) = FabricEra.Classify(id, dependencies);
        if (modern)
        {
            sink.AddMod(mod);
        }

        if (legacy)
        {
            sink.AddMod(mod with { Loader = ModLoader.LegacyFabric });
        }
    }

    /// <summary>The homepage, falling back to the source repository; shared by Fabric and Quilt <c>contact</c> objects.</summary>
    internal static string? ReadHomepage(ref Utf8JsonReader reader)
    {
        string? homepage = null, sources = null;
        if (Json.EnterObject(ref reader))
        {
            while (Json.NextProperty(ref reader))
            {
                if (reader.ValueTextEquals("homepage"u8))
                {
                    homepage = Json.ReadString(ref reader);
                }
                else if (reader.ValueTextEquals("sources"u8))
                {
                    sources = Json.ReadString(ref reader);
                }
                else
                {
                    Json.SkipValue(ref reader);
                }
            }
        }

        return string.IsNullOrWhiteSpace(homepage) ? sources : homepage;
    }

    private static DependencyKind? DependencyKindOf(ref Utf8JsonReader reader) =>
        reader.ValueTextEquals("depends"u8) ? DependencyKind.Required
        : reader.ValueTextEquals("recommends"u8) ? DependencyKind.Recommended
        : reader.ValueTextEquals("suggests"u8) ? DependencyKind.Optional
        : reader.ValueTextEquals("conflicts"u8) ? DependencyKind.Discouraged
        : reader.ValueTextEquals("breaks"u8) ? DependencyKind.Incompatible
        : null;

    private static void ReadDependencies(ref Utf8JsonReader reader, DependencyKind kind, List<ModDependency> dependencies)
    {
        if (!Json.EnterObject(ref reader))
        {
            return;
        }

        while (Json.NextProperty(ref reader))
        {
            var modId = reader.GetString()!;
            dependencies.Add(new ModDependency(modId, Json.ReadVersionRange(ref reader), kind));
        }
    }

    private static void ReadJars(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        if (!Json.EnterArray(ref reader))
        {
            return;
        }

        while (Json.NextItem(ref reader))
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            while (Json.NextProperty(ref reader))
            {
                if (!reader.ValueTextEquals("file"u8))
                {
                    Json.SkipValue(ref reader);
                }
                else if (Json.ReadString(ref reader) is { } file)
                {
                    sink.AddNestedJar(file, JarInJarSource.Fabric);
                }
            }
        }
    }
}
