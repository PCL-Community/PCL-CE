using System;
using System.IO;
using System.Threading;
using PCL.Core.Minecraft.ModParser.Archive;
using PCL.Core.Minecraft.ModParser.Resolution;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>
/// The default <see cref="IJarParser"/>: reads only the zip central directory, the metadata files and the nested jars
/// it needs, through pooled buffers and positional, non-locking file reads.
/// </summary>
/// <example>
/// <code>
/// JarNode mod = JarParser.Default.Parse("mods/sodium.jar");
/// foreach (JarNode jar in mod.Descendants())
///     Console.WriteLine($"{jar.FullPath}: {string.Join(", ", jar.Mods)}");
/// </code>
/// </example>
public sealed class JarParser : IJarParser
{
    private readonly JarTreeResolver _resolver;

    /// <summary>Creates a parser.</summary>
    /// <param name="options">The options; <see langword="null"/> for <see cref="JarParserOptions.Default"/>.</param>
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
    public JarNode Parse(Stream stream, string? name = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();
        IByteSource source = stream.CanSeek ? new StreamByteSource(stream) : MemoryByteSource.CopyFrom(stream);
        using var archive = ZipJarArchive.Open(source);
        return _resolver.Resolve(archive, name ?? (stream as FileStream)?.Name ?? "<stream>", cancellationToken);
    }
}
