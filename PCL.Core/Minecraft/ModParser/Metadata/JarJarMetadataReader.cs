using System;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads <c>META-INF/jarjar/metadata.json</c>, the Jar-in-Jar declarations of Forge (1.18.2+) and NeoForge,
/// including the Maven coordinates of each embedded artifact.
/// </summary>
internal sealed class JarJarMetadataReader : IJarMetadataReader
{
    public string EntryPath => "META-INF/jarjar/metadata.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        while (Json.NextProperty(ref reader))
        {
            if (!reader.ValueTextEquals("jars"u8))
            {
                Json.SkipValue(ref reader);
            }
            else if (Json.EnterArray(ref reader))
            {
                while (Json.NextItem(ref reader))
                {
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        ReadJar(ref reader, sink);
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
        }
    }

    private static void ReadJar(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        string? path = null, group = null, artifact = null, version = null, range = null;
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("path"u8))
            {
                path = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("identifier"u8))
            {
                (group, artifact) = ReadPair(ref reader, "group"u8, "artifact"u8);
            }
            else if (reader.ValueTextEquals("version"u8))
            {
                (version, range) = ReadPair(ref reader, "artifactVersion"u8, "range"u8);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        if (path is not null)
        {
            var coordinates = group is null || artifact is null ? null : new MavenArtifact(group, artifact, version, range);
            sink.AddNestedJar(path, JarInJarSource.JarJar, coordinates);
        }
    }

    private static (string? First, string? Second) ReadPair(ref Utf8JsonReader reader, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        string? firstValue = null, secondValue = null;
        if (Json.EnterObject(ref reader))
        {
            while (Json.NextProperty(ref reader))
            {
                if (reader.ValueTextEquals(first))
                {
                    firstValue = Json.ReadString(ref reader);
                }
                else if (reader.ValueTextEquals(second))
                {
                    secondValue = Json.ReadString(ref reader);
                }
                else
                {
                    Json.SkipValue(ref reader);
                }
            }
        }

        return (firstValue, secondValue);
    }
}
