using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads <c>litemod.json</c>, the metadata of LiteLoader mods (<c>.litemod</c> or <c>.jar</c> files). LiteLoader uses the
/// <c>name</c> as the mod id; <c>mcversion</c> becomes a required <c>minecraft</c> dependency, and <c>dependsOn</c> and
/// <c>requiredAPIs</c> become required dependencies.
/// </summary>
internal sealed class LiteModReader : IJarMetadataReader
{
    public string EntryPath => "litemod.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        string? id = null, version = null, name = null, description = null, url = null, minecraft = null;
        List<string> authors = [];
        List<ModDependency> dependencies = [];
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("name"u8))
            {
                id = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("displayName"u8))
            {
                name = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("version"u8))
            {
                version = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("description"u8))
            {
                description = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("url"u8))
            {
                url = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("author"u8))
            {
                authors = Json.ReadPeople(ref reader);
            }
            else if (reader.ValueTextEquals("mcversion"u8))
            {
                minecraft = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("dependsOn"u8) || reader.ValueTextEquals("requiredAPIs"u8))
            {
                dependencies.AddRange(Json.ReadStrings(ref reader).Select(dependency => new ModDependency(dependency, null, DependencyKind.Required)));
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(minecraft))
        {
            dependencies.Insert(0, new ModDependency("minecraft", minecraft, DependencyKind.Required));
        }

        sink.AddMod(new ModInfo
        {
            Loader = ModLoader.LiteLoader,
            Id = id,
            Version = version,
            Name = name ?? id,
            Description = description,
            Authors = authors,
            Url = url,
            Dependencies = dependencies,
        });
    }
}
