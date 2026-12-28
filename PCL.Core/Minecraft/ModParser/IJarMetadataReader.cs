using System;
using System.IO;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>
/// Reads one metadata file of a jar (for example <c>fabric.mod.json</c>) and reports the mods and nested jars it declares.
/// </summary>
/// <remarks>
/// This is the extension point for additional loaders or metadata formats; register implementations through
/// <see cref="JarParserOptions.MetadataReaders"/>. Implementations must be stateless and thread-safe.
/// Throw <see cref="InvalidDataException"/> for malformed content: the parser records it as a
/// <see cref="JarProblemKind.InvalidMetadata"/> problem and keeps whatever was reported before the failure.
/// </remarks>
public interface IJarMetadataReader
{
    /// <summary>The path of the entry this reader consumes, relative to the jar root, for example <c>fabric.mod.json</c>.</summary>
    string EntryPath { get; }

    /// <summary>Parses the uncompressed content of <see cref="EntryPath"/>.</summary>
    /// <param name="content">The raw (usually UTF-8) entry content. Valid only for the duration of the call.</param>
    /// <param name="sink">Receives the discovered mods, nested jars and jar version.</param>
    void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink);
}
