using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads <c>fabric.mod.json</c>: the mod (as <see cref="ModLoader.Fabric" />,
/// <see cref="ModLoader.LegacyFabric" />, or both when its Minecraft range spans both eras)
/// and the <c>jars[].file</c> Jar-in-Jar declarations.
/// </summary>
internal sealed class FabricModJsonReader : IJarMetadataReader
{
    public string EntryPath => "fabric.mod.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        string? id = null, version = null, name = null, description = null, url = null, icon = null;
        IReadOnlyList<string> authors = [], provides = [];
        List<ModDependency>? dependencies = null;
        while (Json.NextProperty(ref reader))
            if (_Matches(ref reader, "id"u8))
                id = Json.ReadString(ref reader);
            else if (_Matches(ref reader, "version"u8))
                version = Json.ReadString(ref reader);
            else if (_Matches(ref reader, "name"u8))
                name = Json.ReadString(ref reader);
            else if (_Matches(ref reader, "description"u8))
                description = Json.ReadString(ref reader);
            else if (_Matches(ref reader, "authors"u8))
                authors = Json.ReadPeople(ref reader);
            else if (_Matches(ref reader, "contact"u8))
                url = ReadHomepage(ref reader);
            else if (_Matches(ref reader, "icon"u8))
                icon = Json.ReadIconPath(ref reader);
            else if (_Matches(ref reader, "provides"u8))
                provides = Json.ReadStrings(ref reader);
            else if (_Matches(ref reader, "jars"u8))
                _ReadJars(ref reader, sink);
            else if (_DependencyKindOf(ref reader) is { } kind)
                _ReadDependencies(ref reader, kind, dependencies ??= []);
            else
                Json.SkipValue(ref reader);

        if (id is null) return;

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
            Dependencies = dependencies ?? (IReadOnlyList<ModDependency>)[],
            Provides = provides
        };
        var (legacy, modern) = FabricEra.Classify(id, mod.Dependencies);
        if (modern) sink.AddMod(mod);

        if (legacy)
            sink.AddMod(
                mod with
                {
                    Loader = ModLoader.LegacyFabric
                });
    }

    /// <summary>
    /// The homepage, falling back to the source repository; shared by Fabric and Quilt
    /// <c>contact</c> objects.
    /// </summary>
    internal static string? ReadHomepage(ref Utf8JsonReader reader)
    {
        string? homepage = null, sources = null;
        if (Json.EnterObject(ref reader))
            while (Json.NextProperty(ref reader))
                if (_Matches(ref reader, "homepage"u8))
                    homepage = Json.ReadString(ref reader);
                else if (_Matches(ref reader, "sources"u8))
                    sources = Json.ReadString(ref reader);
                else
                    Json.SkipValue(ref reader);

        return string.IsNullOrWhiteSpace(homepage) ? sources : homepage;
    }

    private static bool _Matches(ref Utf8JsonReader reader, ReadOnlySpan<byte> key)
    {
        return reader.ValueIsEscaped
            ? reader.ValueTextEquals(key)
            : reader.ValueSpan.SequenceEqual(key);
    }

    private static DependencyKind? _DependencyKindOf(ref Utf8JsonReader reader)
    {
        return _Matches(ref reader, "depends"u8) ? DependencyKind.Required
            : _Matches(ref reader, "recommends"u8) ? DependencyKind.Recommended
            : _Matches(ref reader, "suggests"u8) ? DependencyKind.Optional
            : _Matches(ref reader, "conflicts"u8) ? DependencyKind.Discouraged
            : _Matches(ref reader, "breaks"u8) ? DependencyKind.Incompatible
            : null;
    }

    private static void _ReadDependencies(
        ref Utf8JsonReader reader,
        DependencyKind kind,
        List<ModDependency> dependencies)
    {
        if (!Json.EnterObject(ref reader)) return;

        while (Json.NextProperty(ref reader))
        {
            var modId = reader.GetString()!;
            dependencies.Add(new ModDependency(modId, Json.ReadVersionRange(ref reader), kind));
        }
    }

    private static void _ReadJars(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        if (!Json.EnterArray(ref reader)) return;

        while (Json.NextItem(ref reader))
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            while (Json.NextProperty(ref reader))
                if (!reader.ValueTextEquals("file"u8))
                    Json.SkipValue(ref reader);
                else if (Json.ReadString(ref reader) is { } file)
                    sink.AddNestedJar(file, JarInJarSource.Fabric);
        }
    }
}