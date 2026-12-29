using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>Location and sizes of an archive entry.</summary>
internal readonly record struct ArchiveEntry(
    long LocalHeaderOffset,
    long CompressedSize,
    long UncompressedSize,
    ushort Method,
    ushort Flags,
    uint Crc32);

/// <summary>Read access to the entries of an open jar archive.</summary>
/// <remarks>Corrupt archive structures surface as <see cref="InvalidDataException"/>.</remarks>
internal interface IJarArchive : IDisposable
{
    /// <summary>The size of the archive in bytes.</summary>
    long Length { get; }

    /// <summary>Finds the file entry with exactly the given path.</summary>
    bool TryGetEntry(string path, out ArchiveEntry entry);

    /// <summary>Finds entries for multiple UTF-8 encoded paths in a single pass over the directory.</summary>
    void FindNamedEntries(ReadOnlySpan<byte[]> utf8Names, Span<ArchiveEntry?> results);

    /// <summary>Lists the paths of file entries whose name ends with <paramref name="extension"/> (ASCII, case-insensitive).</summary>
    IReadOnlyList<string> FindEntries(string extension);

    /// <summary>Decompresses an entry into a pooled buffer owned by the caller.</summary>
    IMemoryOwner<byte> ReadEntry(in ArchiveEntry entry);

    /// <summary>Opens an entry that is itself an archive. The result must be disposed before this archive.</summary>
    IJarArchive OpenNested(in ArchiveEntry entry);
}
