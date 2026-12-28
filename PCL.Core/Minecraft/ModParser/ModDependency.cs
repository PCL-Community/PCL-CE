namespace PCL.Core.Minecraft.ModParser;

/// <summary>A dependency declared by a mod.</summary>
/// <param name="ModId">The id of the mod (or API, for LiteLoader <c>requiredAPIs</c>) depended on.</param>
/// <param name="VersionRange">
/// The accepted versions in the loader's own syntax, or <see langword="null"/> when not declared: Fabric/Quilt predicates
/// such as <c>&gt;=1.2 &lt;2</c> or <c>*</c> (alternatives joined with <c> || </c>), Maven ranges such as <c>[1.2,2)</c>
/// for Forge and NeoForge, or a plain version such as <c>1.12.2</c> for <c>mcversion</c>.
/// </param>
/// <param name="Kind">How strongly the mod relates to the dependency.</param>
/// <param name="Side">The physical side on which the dependency applies.</param>
public sealed record ModDependency(
    string ModId,
    string? VersionRange,
    DependencyKind Kind,
    DependencySide Side = DependencySide.Both)
{
    /// <inheritdoc />
    public override string ToString() => $"{Kind} {ModId} {VersionRange}".TrimEnd();
}
