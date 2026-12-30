using System;
using System.IO;
using System.Text;
using System.Threading;
using PCL.Core.Minecraft.ModParser.Archive;
using PCL.Core.Minecraft.ModParser.Resolution;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>
/// The default <see cref="IJarParser" />: reads only the zip central directory, the
/// metadata files and the nested jars it needs, through pooled buffers and positional,
/// non-locking file reads.
/// </summary>
/// <example>
///     <code>
/// JarNode mod = JarParser.Default.Parse("mods/sodium.jar");
/// foreach (JarNode jar in mod.Descendants())
///     Console.WriteLine($"{jar.FullPath}: {string.Join(", ", jar.Mods)}");
/// </code>
/// </example>
public sealed class JarParser : IJarParser
{
    private readonly JarTreeResolver _resolver;

    /// <summary>Creates a parser.</summary>
    /// <param name="options">
    /// The options; <see langword="null" /> for
    /// <see cref="JarParserOptions.Default" />.
    /// </param>
    public JarParser(JarParserOptions? options = null)
    {
        options ??= JarParserOptions.Default;
        _resolver = new JarTreeResolver(options.MetadataReaders, options);
    }

    /// <summary>A shared parser with the default options.</summary>
    public static JarParser Default { get; } = new();

    /// <inheritdoc />
    public JarNode Parse(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        cancellationToken.ThrowIfCancellationRequested();
        using var archive = ZipJarArchive.Open(FileByteSource.Open(path));
        return _resolver.Resolve(archive, path, cancellationToken);
    }

    /// <inheritdoc />
    public JarNode Parse(
        Stream stream,
        string? name = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();
        IByteSource source = stream.CanSeek
            ? new StreamByteSource(stream)
            : MemoryByteSource.CopyFrom(stream);
        using var archive = ZipJarArchive.Open(source);
        return _resolver.Resolve(
            archive,
            name ?? (stream as FileStream)?.Name ?? "<stream>",
            cancellationToken);
    }

    /// <summary>
    /// Extracts the first matching entry from <paramref name="archivePath" /> using
    /// zero-allocation central directory scanning. <paramref name="resolveTargetPath" /> receives
    /// <c>(archiveLength, uncompressedSize, compressedSize)</c> before decompression; if the
    /// returned file already exists on disk, decompression is skipped.
    /// </summary>
    public static string? TryExtractEntry(
        string archivePath,
        ReadOnlySpan<string> candidatePaths,
        Func<long, long, long, string> resolveTargetPath,
        int maxEntrySize = 8 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(resolveTargetPath);
        return _TryExtractEntryCore(
            archivePath,
            candidatePaths,
            (length, size, compressed, _) => resolveTargetPath(length, size, compressed),
            maxEntrySize,
            false);
    }

    public static string? TryExtractCachedEntry(
        string archivePath,
        ReadOnlySpan<string> candidatePaths,
        Func<long, long, long, uint, string> resolveTargetPath,
        int maxEntrySize = 8 * 1024 * 1024)
    {
        return _TryExtractEntryCore(
            archivePath,
            candidatePaths,
            resolveTargetPath,
            maxEntrySize,
            true);
    }

    private static string? _TryExtractEntryCore(
        string archivePath,
        ReadOnlySpan<string> candidatePaths,
        Func<long, long, long, uint, string> resolveTargetPath,
        int maxEntrySize,
        bool checkLength)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        ArgumentNullException.ThrowIfNull(resolveTargetPath);
        if (candidatePaths.IsEmpty) return null;

        var encodedPaths = new byte[candidatePaths.Length][];
        var validCount = 0;
        for (var i = 0; i < candidatePaths.Length; i++)
        {
            var normalized = candidatePaths[i].Trim().TrimStart('/').Replace('\\', '/');
            if (normalized.Length == 0)
            {
                encodedPaths[i] = [];
                continue;
            }

            encodedPaths[i] = Encoding.UTF8.GetBytes(normalized);
            validCount++;
        }

        if (validCount == 0) return null;

        using var archive = ZipJarArchive.Open(FileByteSource.Open(archivePath));
        var found = encodedPaths.Length <= 16
            ? stackalloc ArchiveEntry?[encodedPaths.Length]
            : new ArchiveEntry?[encodedPaths.Length];
        archive.FindNamedEntries(encodedPaths, found);

        ArchiveEntry matched = default;
        var hasMatch = false;
        foreach (var t in found)
            if (t is { UncompressedSize: > 0 } entry
                && entry.UncompressedSize <= maxEntrySize)
            {
                matched = entry;
                hasMatch = true;
                break;
            }

        if (!hasMatch) return null;

        var targetPath = resolveTargetPath(
            archive.Length,
            matched.UncompressedSize,
            matched.CompressedSize,
            matched.Crc32);
        var cached = new FileInfo(targetPath);
        if (cached.Exists && (!checkLength || cached.Length == matched.UncompressedSize))
            return targetPath;

        using var content = archive.ReadEntry(matched);
        var parentDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(parentDir)) Directory.CreateDirectory(parentDir);

        using var output = new FileStream(
            targetPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read);
        output.Write(content.Memory.Span);
        return targetPath;
    }
}