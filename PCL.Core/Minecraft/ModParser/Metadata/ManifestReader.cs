using System;
using System.Buffers;
using System.Text;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads the main section of <c>META-INF/MANIFEST.MF</c>: the jar version (<c>Implementation-Version</c>) and
/// manifest-based Jar-in-Jar declarations: <c>ContainedDeps</c> (Forge 1.12.2 and earlier) and
/// <c>Embedded-Dependencies-Mod</c> (Sinytra Connector).
/// </summary>
internal sealed class ManifestReader : IJarMetadataReader
{
    public string EntryPath => "META-INF/MANIFEST.MF";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        // Attribute values wrap at 72 bytes onto continuation lines that start with a space;
        // the logical value is reassembled here before decoding, so multi-byte characters survive.
        var value = ArrayPool<byte>.Shared.Rent(content.Length);
        try
        {
            Attribute attribute = default;
            var length = 0;
            var started = false;
            while (!content.IsEmpty)
            {
                var line = NextLine(ref content);
                if (line.IsEmpty)
                {
                    if (started)
                    {
                        break; // End of the main section.
                    }

                    continue;
                }

                started = true;
                if (line[0] == ' ')
                {
                    if (attribute != default)
                    {
                        line[1..].CopyTo(value.AsSpan(length));
                        length += line.Length - 1;
                    }

                    continue;
                }

                Emit(attribute, value.AsSpan(0, length), sink);
                var colon = line.IndexOf((byte)':');
                attribute = colon > 0 ? Identify(line[..colon]) : default;
                var text = colon > 0 ? line[(colon + 1)..].TrimStart((byte)' ') : default;
                text.CopyTo(value);
                length = text.Length;
            }

            Emit(attribute, value.AsSpan(0, length), sink);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(value);
        }
    }

    private static ReadOnlySpan<byte> NextLine(ref ReadOnlySpan<byte> content)
    {
        var end = content.IndexOfAny((byte)'\r', (byte)'\n');
        if (end < 0)
        {
            var last = content;
            content = default;
            return last;
        }

        var line = content[..end];
        var breakLength = content[end] == '\r' && end + 1 < content.Length && content[end + 1] == '\n' ? 2 : 1;
        content = content[(end + breakLength)..];
        return line;
    }

    private static Attribute Identify(ReadOnlySpan<byte> name) =>
        Ascii.EqualsIgnoreCase(name, "Implementation-Version"u8) ? Attribute.ImplementationVersion
        : Ascii.EqualsIgnoreCase(name, "ContainedDeps"u8) ? Attribute.ContainedDeps
        : Ascii.EqualsIgnoreCase(name, "Embedded-Dependencies-Mod"u8) ? Attribute.EmbeddedDependencies
        : default;

    private static void Emit(Attribute attribute, ReadOnlySpan<byte> value, IJarMetadataSink sink)
    {
        if (attribute == default || value.Trim((byte)' ').IsEmpty)
        {
            return;
        }

        var text = Encoding.UTF8.GetString(value).Trim();
        if (attribute == Attribute.ImplementationVersion)
        {
            sink.SetJarVersion(text);
            return;
        }

        foreach (var path in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            sink.AddNestedJar(path, JarInJarSource.Manifest);
        }
    }

    private enum Attribute
    {
        None,
        ImplementationVersion,
        ContainedDeps,
        EmbeddedDependencies,
    }
}
