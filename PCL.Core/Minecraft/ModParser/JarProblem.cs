namespace PCL.Core.Minecraft.ModParser;

/// <summary>The category of a <see cref="JarProblem"/>.</summary>
public enum JarProblemKind
{
    /// <summary>A declared nested jar does not exist in its parent.</summary>
    MissingEntry,

    /// <summary>A metadata file is malformed; whatever was read before the error is kept.</summary>
    InvalidMetadata,

    /// <summary>A nested jar is not a readable zip archive (corrupt, encrypted or using an unsupported compression).</summary>
    InvalidArchive,

    /// <summary>An entry exceeds <see cref="JarParserOptions.MaxMetadataSize"/> or <see cref="JarParserOptions.MaxNestedJarSize"/>.</summary>
    LimitExceeded,
}

/// <summary>A non-fatal problem found while inspecting a jar. Parsing continues past it.</summary>
/// <param name="Kind">The category of the problem.</param>
/// <param name="EntryPath">The entry the problem concerns.</param>
/// <param name="Message">A human-readable description.</param>
public sealed record JarProblem(JarProblemKind Kind, string EntryPath, string Message);
