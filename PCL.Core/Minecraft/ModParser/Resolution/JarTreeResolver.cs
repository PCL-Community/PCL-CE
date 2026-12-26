using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using PCL.Core.Minecraft.ModParser.Archive;

namespace PCL.Core.Minecraft.ModParser.Resolution;

/// <summary>
/// Walks a jar depth-first: reads its metadata, then inspects every declared nested jar.
/// Only one nested jar per level is held in memory at a time, and each is released as soon as its subtree is built.
/// Problems inside nested jars are recorded on the affected node instead of aborting the walk.
/// </summary>
internal sealed class JarTreeResolver(IReadOnlyList<IJarMetadataReader> readers, JarParserOptions options)
{
    public JarNode Resolve(IJarArchive archive, string path, CancellationToken cancellationToken) =>
        Inspect(archive, new NestedJarDeclaration(path, JarInJarSource.None, null), depth: 0, cancellationToken);

    private JarNode Inspect(IJarArchive archive, NestedJarDeclaration jar, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var metadata = new JarMetadataCollector();
        foreach (var reader in readers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadMetadata(archive, reader, metadata);
        }

        var nestedJars = options.ScanNestedJars ? InspectNestedJars(archive, metadata, depth, cancellationToken) : [];
        return new JarNode(jar.Path, archive.Length, jar.Source, jar.Artifact, metadata.GetMods(), nestedJars, metadata.Problems);
    }

    private JarNode[] InspectNestedJars(IJarArchive archive, JarMetadataCollector metadata, int depth, CancellationToken cancellationToken)
    {
        if (options.IncludeUndeclaredJars)
        {
            foreach (var path in archive.FindEntries(".jar"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                metadata.AddNestedJar(path, JarInJarSource.None);
            }
        }

        var declarations = metadata.NestedJars;
        var nestedJars = declarations.Count == 0 ? [] : new JarNode[declarations.Count];
        for (var i = 0; i < nestedJars.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            nestedJars[i] = InspectNested(archive, declarations[i], depth + 1, cancellationToken);
        }

        return nestedJars;
    }

    private JarNode InspectNested(IJarArchive parent, NestedJarDeclaration jar, int depth, CancellationToken cancellationToken)
    {
        if (!parent.TryGetEntry(jar.Path, out var entry))
        {
            return Leaf(jar, 0, JarProblemKind.MissingEntry, "The declared nested jar does not exist.");
        }

        if (depth > options.MaxDepth)
        {
            return Leaf(jar, entry.UncompressedSize);
        }

        if (entry.UncompressedSize > options.MaxNestedJarSize)
        {
            return Leaf(jar, entry.UncompressedSize, JarProblemKind.LimitExceeded,
                $"The nested jar is {entry.UncompressedSize} bytes, more than {nameof(JarParserOptions.MaxNestedJarSize)}.");
        }

        try
        {
            using var archive = parent.OpenNested(entry);
            return Inspect(archive, jar, depth, cancellationToken);
        }
        catch (InvalidDataException e)
        {
            return Leaf(jar, entry.UncompressedSize, JarProblemKind.InvalidArchive, e.Message);
        }
    }

    private void ReadMetadata(IJarArchive archive, IJarMetadataReader reader, JarMetadataCollector metadata)
    {
        if (!archive.TryGetEntry(reader.EntryPath, out var entry))
        {
            return;
        }

        if (entry.UncompressedSize > options.MaxMetadataSize)
        {
            metadata.AddProblem(JarProblemKind.LimitExceeded, reader.EntryPath,
                $"The metadata file is {entry.UncompressedSize} bytes, more than {nameof(JarParserOptions.MaxMetadataSize)}.");
            return;
        }

        try
        {
            using var content = archive.ReadEntry(entry);
            metadata.CurrentEntry = reader.EntryPath;
            reader.Read(content.Memory.Span, metadata);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or FormatException or InvalidOperationException)
        {
            metadata.AddProblem(JarProblemKind.InvalidMetadata, reader.EntryPath, e.Message);
        }
    }

    private static JarNode Leaf(NestedJarDeclaration jar, long size, JarProblemKind? problem = null, string? message = null) =>
        new(jar.Path, size, jar.Source, jar.Artifact, [], [],
            problem is { } kind ? [new JarProblem(kind, jar.Path, message!)] : []);
}
