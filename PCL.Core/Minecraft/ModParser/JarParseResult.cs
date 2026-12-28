using System;
using System.Diagnostics.CodeAnalysis;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>The outcome of parsing one file in a batch.</summary>
/// <param name="Path">The parsed file.</param>
/// <param name="Jar">The parsed tree, or <see langword="null"/> when parsing failed.</param>
/// <param name="Error">The failure, or <see langword="null"/> when parsing succeeded.</param>
public sealed record JarParseResult(string Path, JarNode? Jar, Exception? Error)
{
    /// <summary>Whether the file was parsed.</summary>
    [MemberNotNullWhen(true, nameof(Jar))]
    public bool Succeeded => Jar is not null;
}
