using System;
using System.Collections.Generic;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>Configures a <see cref="JarParser"/>. Use <c>with</c> expressions to derive variants.</summary>
/// <remarks>Values are validated when set, so invalid options cannot be created.</remarks>
public sealed record JarParserOptions
{
    /// <summary>The default options.</summary>
    public static JarParserOptions Default { get; } = new();

    /// <summary>
    /// Whether to scan for Jar-in-Jar dependencies at all. When <see langword="false"/>, only the mods of the file itself
    /// are read: no nested jar is listed, opened or inflated, and <see cref="MaxDepth"/>,
    /// <see cref="IncludeUndeclaredJars"/> and <see cref="MaxNestedJarSize"/> have no effect. Default: <see langword="true"/>.
    /// </summary>
    public bool ScanNestedJars { get; init; } = true;

    /// <summary>
    /// The deepest nesting level whose jars are opened and inspected; the root is level 0, so 1 opens the root's direct
    /// nested jars. Jars declared deeper are still listed, without their mods or nested jars. At least 1; to skip
    /// Jar-in-Jar entirely, set <see cref="ScanNestedJars"/> to <see langword="false"/>. Default: 8.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public int MaxDepth
    {
        get;
        init => field = Positive(value, nameof(MaxDepth));
    } = 8;

    /// <summary>
    /// Also lists <c>.jar</c> entries that no metadata declares (reported with <see cref="JarInJarSource.None"/>).
    /// Loaders ignore such jars, so this is off by default.
    /// </summary>
    public bool IncludeUndeclaredJars { get; init; }

    /// <summary>The largest metadata file read, in bytes; larger ones are reported as problems. At least 1. Default: 4 MiB.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public int MaxMetadataSize
    {
        get;
        init => field = Positive(value, nameof(MaxMetadataSize));
    } = 4 * 1024 * 1024;

    /// <summary>
    /// The largest nested jar inspected, in uncompressed bytes. Compressed nested jars are inflated into pooled memory,
    /// so this bounds the memory used per nesting level. At least 1. Default: 256 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public int MaxNestedJarSize
    {
        get;
        init => field = Positive(value, nameof(MaxNestedJarSize));
    } = 256 * 1024 * 1024;

    /// <summary>The metadata readers to apply to every jar, copied when set. Default: <see cref="JarMetadataReaders.All"/>.</summary>
    /// <exception cref="ArgumentNullException">The list is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The list contains <see langword="null"/>.</exception>
    public IReadOnlyList<IJarMetadataReader> MetadataReaders
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(MetadataReaders));
            IJarMetadataReader[] readers = [.. value];
            if (Array.IndexOf(readers, null) >= 0)
            {
                throw new ArgumentException("Metadata readers must not be null.", nameof(MetadataReaders));
            }

            field = readers;
        }
    } = JarMetadataReaders.All;

    private static int Positive(int value, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
        return value;
    }
}
