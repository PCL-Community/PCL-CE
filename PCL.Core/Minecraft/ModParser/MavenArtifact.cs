namespace PCL.Core.Minecraft.ModParser;

/// <summary>Maven coordinates of a nested jar, as declared by JarJar metadata.</summary>
/// <param name="Group">The group id.</param>
/// <param name="Name">The artifact id.</param>
/// <param name="Version">The exact version of the embedded artifact, if declared.</param>
/// <param name="VersionRange">The version range the embedding mod accepts, for example <c>[1.0,)</c>.</param>
public sealed record MavenArtifact(string Group, string Name, string? Version, string? VersionRange)
{
    /// <inheritdoc />
    public override string ToString() => Version is null ? $"{Group}:{Name}" : $"{Group}:{Name}:{Version}";
}
