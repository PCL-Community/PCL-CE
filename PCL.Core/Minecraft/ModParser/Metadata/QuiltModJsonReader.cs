using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>Reads <c>quilt.mod.json</c>: the mod and the <c>quilt_loader.jars</c> Jar-in-Jar declarations.</summary>
internal sealed class QuiltModJsonReader : IJarMetadataReader
{
    public string EntryPath => "quilt.mod.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("quilt_loader"u8))
            {
                ReadLoader(ref reader, sink);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }
    }

    private static void ReadLoader(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        if (!Json.EnterObject(ref reader))
        {
            return;
        }

        string? id = null, version = null, loaderIcon = null;
        var metadata = new Metadata();
        List<ModDependency> dependencies = [];
        List<string> provides = [];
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
            else if (reader.ValueTextEquals("metadata"u8))
            {
                metadata = ReadMetadata(ref reader);
            }
            else if (reader.ValueTextEquals("icon"u8))
            {
                loaderIcon = Json.ReadIconPath(ref reader);
            }
            else if (reader.ValueTextEquals("depends"u8))
            {
                ReadDependencies(ref reader, DependencyKind.Required, dependencies);
            }
            else if (reader.ValueTextEquals("breaks"u8))
            {
                ReadDependencies(ref reader, DependencyKind.Incompatible, dependencies);
            }
            else if (reader.ValueTextEquals("provides"u8))
            {
                ReadProvides(ref reader, provides);
            }
            else if (reader.ValueTextEquals("jars"u8))
            {
                foreach (var path in Json.ReadStrings(ref reader))
                {
                    sink.AddNestedJar(path, JarInJarSource.Quilt);
                }
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        if (id is not null)
        {
            sink.AddMod(new ModInfo
            {
                Loader = ModLoader.Quilt,
                Id = id,
                Version = version,
                Name = metadata.Name,
                Description = metadata.Description,
                Authors = metadata.Contributors,
                Url = metadata.Url,
                IconPath = metadata.Icon ?? loaderIcon,
                Dependencies = dependencies,
                Provides = provides,
            });
        }
    }

    private static Metadata ReadMetadata(ref Utf8JsonReader reader)
    {
        var metadata = new Metadata();
        if (!Json.EnterObject(ref reader))
        {
            return metadata;
        }

        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("name"u8))
            {
                metadata.Name = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("description"u8))
            {
                metadata.Description = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("contributors"u8))
            {
                metadata.Contributors = Json.ReadPeople(ref reader);
            }
            else if (reader.ValueTextEquals("contact"u8))
            {
                metadata.Url = FabricModJsonReader.ReadHomepage(ref reader);
            }
            else if (reader.ValueTextEquals("icon"u8))
            {
                metadata.Icon = Json.ReadIconPath(ref reader);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        return metadata;
    }

    /// <summary>Reads an array of <c>"id"</c> strings and <c>{"id", "versions", "optional"}</c> objects.</summary>
    private static void ReadDependencies(ref Utf8JsonReader reader, DependencyKind kind, List<ModDependency> dependencies)
    {
        reader.Read();
        ReadDependency(ref reader, kind, dependencies);
    }

    private static void ReadDependency(ref Utf8JsonReader reader, DependencyKind kind, List<ModDependency> dependencies)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                dependencies.Add(new ModDependency(reader.GetString()!, null, kind));
                break;
            case JsonTokenType.StartArray: // A list, or a group of alternatives: each member is reported.
                while (Json.NextItem(ref reader))
                {
                    ReadDependency(ref reader, kind, dependencies);
                }

                break;
            case JsonTokenType.StartObject:
                string? id = null, versions = null;
                var optional = false;
                while (Json.NextProperty(ref reader))
                {
                    if (reader.ValueTextEquals("id"u8))
                    {
                        id = Json.ReadString(ref reader);
                    }
                    else if (reader.ValueTextEquals("versions"u8))
                    {
                        versions = Json.ReadVersionRange(ref reader);
                    }
                    else if (reader.ValueTextEquals("optional"u8))
                    {
                        optional = Json.ReadString(ref reader) == "true";
                    }
                    else
                    {
                        Json.SkipValue(ref reader);
                    }
                }

                if (id is not null)
                {
                    dependencies.Add(new ModDependency(id, versions, optional && kind == DependencyKind.Required ? DependencyKind.Optional : kind));
                }

                break;
            default:
                reader.Skip();
                break;
        }
    }

    private static void ReadProvides(ref Utf8JsonReader reader, List<string> provides)
    {
        if (!Json.EnterArray(ref reader))
        {
            return;
        }

        while (Json.NextItem(ref reader))
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                provides.Add(Json.GetString(ref reader) ?? "");
                continue;
            }

            while (Json.NextProperty(ref reader))
            {
                if (!reader.ValueTextEquals("id"u8))
                {
                    Json.SkipValue(ref reader);
                }
                else if (Json.ReadString(ref reader) is { } id)
                {
                    provides.Add(id);
                }
            }
        }

        provides.RemoveAll(string.IsNullOrEmpty);
    }

    private sealed class Metadata
    {
        public string? Name { get; set; }

        public string? Description { get; set; }

        public List<string> Contributors { get; set; } = [];

        public string? Url { get; set; }

        public string? Icon { get; set; }
    }
}
