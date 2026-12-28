using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads <c>mcmod.info</c>, the mod descriptions of Forge for Minecraft 1.12.2 and earlier: a bare array of mods or a
/// <c>{"modListVersion": 2, "modList": [...]}</c> object. <c>mcversion</c> becomes a required <c>minecraft</c> dependency.
/// </summary>
/// <remarks>
/// Legacy Forge identifies mods by their <c>@Mod</c> annotation; <c>mcmod.info</c> only describes them, and some
/// LiteLoader and multi-loader jars ship one as well.
/// </remarks>
internal sealed class McModInfoReader : IJarMetadataReader
{
    public string EntryPath => "mcmod.info";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRoot(content);
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            ReadMods(ref reader, sink);
            return;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidDataException("mcmod.info is neither an array nor an object.");
        }

        while (Json.NextProperty(ref reader))
        {
            if (!reader.ValueTextEquals("modList"u8))
            {
                Json.SkipValue(ref reader);
            }
            else if (Json.EnterArray(ref reader))
            {
                ReadMods(ref reader, sink);
            }
        }
    }

    private static void ReadMods(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        while (Json.NextItem(ref reader))
        {
            if (reader.TokenType == JsonTokenType.StartObject)
            {
                ReadMod(ref reader, sink);
            }
            else
            {
                reader.Skip();
            }
        }
    }

    private static void ReadMod(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        string? id = null, version = null, name = null, description = null, url = null, minecraft = null, logoFile = null;
        List<string> authors = [];
        List<ModDependency> dependencies = [];
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("modid"u8))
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
            else if (reader.ValueTextEquals("url"u8))
            {
                url = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("logoFile"u8))
            {
                logoFile = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("mcversion"u8))
            {
                minecraft = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("authorList"u8) || reader.ValueTextEquals("authors"u8))
            {
                authors = Json.ReadPeople(ref reader);
            }
            else if (reader.ValueTextEquals("requiredMods"u8))
            {
                AddDependencies(Json.ReadStrings(ref reader), DependencyKind.Required, dependencies);
            }
            else if (reader.ValueTextEquals("dependencies"u8))
            {
                AddDependencies(Json.ReadStrings(ref reader), DependencyKind.Optional, dependencies);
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
            Loader = ModLoader.Forge,
            Id = id,
            Version = version,
            Name = name,
            Description = description,
            Authors = authors,
            Url = string.IsNullOrWhiteSpace(url) ? null : url,
            IconPath = string.IsNullOrWhiteSpace(logoFile) ? null : logoFile.Trim(),
            Dependencies = dependencies,
        });
    }

    /// <summary>Adds <c>modid</c> or <c>modid@versionRange</c> entries.</summary>
    private static void AddDependencies(List<string> entries, DependencyKind kind, List<ModDependency> dependencies)
    {
        foreach (var entry in entries)
        {
            var at = entry.IndexOf('@', StringComparison.Ordinal);
            dependencies.Add(at < 0 ? new ModDependency(entry, null, kind) : new ModDependency(entry[..at], entry[(at + 1)..], kind));
        }
    }
}
