using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using PCL.Core.Minecraft.ModParser.Archive;

namespace PCL.Core.Minecraft.ModParser.Resolution;

/// <summary>
/// Walks a jar depth-first: reads its metadata, then inspects every declared nested
/// jar. Only one nested jar per level is held in memory at a time, and each is released as
/// soon as its subtree is built. Problems inside nested jars are recorded on the affected node
/// instead of aborting the walk.
/// </summary>
internal sealed class JarTreeResolver(
    IReadOnlyList<IJarMetadataReader> readers,
    JarParserOptions options)
{
    private readonly byte[][] _readerPaths =
    [
        .. readers.Select(static r => Encoding.UTF8.GetBytes(r.EntryPath)), [.. "pack.png"u8]
    ];

    public JarNode Resolve(IJarArchive archive, string path, CancellationToken cancellationToken)
    {
        return _Inspect(
            archive,
            new NestedJarDeclaration(path, JarInJarSource.None, null),
            0,
            cancellationToken);
    }

    private JarNode _Inspect(
        IJarArchive archive,
        NestedJarDeclaration jar,
        int depth,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var metadata = new JarMetadataCollector();
        var count = _readerPaths.Length;
        var entries = count <= 32
            ? stackalloc ArchiveEntry?[count]
            : new ArchiveEntry?[count];
        archive.FindNamedEntries(_readerPaths, entries);

        for (var i = 0; i < readers.Count; i++)
        {
            if (entries[i] is not { } entry) continue;

            cancellationToken.ThrowIfCancellationRequested();
            _ReadMetadata(archive, readers[i], entry, metadata);
        }

        var nestedJars = options.ScanNestedJars
            ? _InspectNestedJars(archive, metadata, depth, cancellationToken)
            : [];
        return new JarNode(
            jar.Path,
            archive.Length,
            jar.Source,
            jar.Artifact,
            metadata.GetMods(),
            nestedJars,
            metadata.Problems)
        {
            HasPackIcon = entries[^1] is { UncompressedSize: > 0 }
        };
    }

    private JarNode[] _InspectNestedJars(
        IJarArchive archive,
        JarMetadataCollector metadata,
        int depth,
        CancellationToken cancellationToken)
    {
        if (options.IncludeUndeclaredJars)
            foreach (var path in archive.FindEntries(".jar"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                metadata.AddNestedJar(path, JarInJarSource.None);
            }

        var declarations = metadata.NestedJars;
        if (declarations.Count == 0) return [];

        var nestedJars = new JarNode[declarations.Count];
        if (declarations.Count == 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = archive.TryGetEntry(declarations[0].Path, out var found)
                ? found
                : (ArchiveEntry?)null;
            nestedJars[0] = _InspectNested(
                archive,
                declarations[0],
                entry,
                depth + 1,
                cancellationToken);
            return nestedJars;
        }

        var nestedPaths = new byte[declarations.Count][];
        for (var i = 0; i < declarations.Count; i++)
            nestedPaths[i] = Encoding.UTF8.GetBytes(declarations[i].Path);

        var nestedEntries = declarations.Count <= 64
            ? stackalloc ArchiveEntry?[declarations.Count]
            : new ArchiveEntry?[declarations.Count];
        archive.FindNamedEntries(nestedPaths, nestedEntries);

        for (var i = 0; i < nestedJars.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            nestedJars[i] = _InspectNested(
                archive,
                declarations[i],
                nestedEntries[i],
                depth + 1,
                cancellationToken);
        }

        return nestedJars;
    }

    private JarNode _InspectNested(
        IJarArchive parent,
        NestedJarDeclaration jar,
        ArchiveEntry? foundEntry,
        int depth,
        CancellationToken cancellationToken)
    {
        if (foundEntry is not { } entry)
            return _Leaf(
                jar,
                0,
                JarProblemKind.MissingEntry,
                "The declared nested jar does not exist.");

        if (depth > options.MaxDepth) return _Leaf(jar, entry.UncompressedSize);

        if (entry.UncompressedSize > options.MaxNestedJarSize)
            return _Leaf(
                jar,
                entry.UncompressedSize,
                JarProblemKind.LimitExceeded,
                $"The nested jar is {entry.UncompressedSize} bytes, more than {nameof(JarParserOptions.MaxNestedJarSize)}.");

        try
        {
            using var archive = parent.OpenNested(entry);
            return _Inspect(archive, jar, depth, cancellationToken);
        }
        catch (InvalidDataException e)
        {
            return _Leaf(jar, entry.UncompressedSize, JarProblemKind.InvalidArchive, e.Message);
        }
    }

    private void _ReadMetadata(
        IJarArchive archive,
        IJarMetadataReader reader,
        in ArchiveEntry entry,
        JarMetadataCollector metadata)
    {
        if (entry.UncompressedSize > options.MaxMetadataSize)
        {
            metadata.AddProblem(
                JarProblemKind.LimitExceeded,
                reader.EntryPath,
                $"The metadata file is {entry.UncompressedSize} bytes, more than {nameof(JarParserOptions.MaxMetadataSize)}.");
            return;
        }

        try
        {
            using var content = archive.ReadEntry(entry);
            metadata.CurrentEntry = reader.EntryPath;
            reader.Read(content.Memory.Span, metadata);
        }
        catch (Exception e) when (
            e is InvalidDataException
                or JsonException
                or FormatException
                or InvalidOperationException)
        {
            metadata.AddProblem(JarProblemKind.InvalidMetadata, reader.EntryPath, e.Message);
        }
    }

    private static JarNode _Leaf(
        NestedJarDeclaration jar,
        long size,
        JarProblemKind? problem = null,
        string? message = null)
    {
        return new JarNode(
            jar.Path,
            size,
            jar.Source,
            jar.Artifact,
            [],
            [],
            problem is { } kind ? [new JarProblem(kind, jar.Path, message!)] : []);
    }
}