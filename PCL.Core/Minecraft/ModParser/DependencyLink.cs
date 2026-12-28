using System.Diagnostics.CodeAnalysis;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>A dependency of a mod in a jar tree, linked to the mod in the same tree that provides it, if any.</summary>
/// <param name="Jar">The jar that defines <paramref name="Mod"/>.</param>
/// <param name="Mod">The mod that declares the dependency.</param>
/// <param name="Dependency">The declared dependency.</param>
/// <param name="ProviderJar">The jar in the tree that provides the dependency, or <see langword="null"/>.</param>
/// <param name="Provider">The mod that provides the dependency, by id or <see cref="ModInfo.Provides"/>, or <see langword="null"/>.</param>
public sealed record DependencyLink(JarNode Jar, ModInfo Mod, ModDependency Dependency, JarNode? ProviderJar, ModInfo? Provider)
{
    /// <summary>
    /// Whether a mod in the same jar tree provides the dependency, typically through Jar-in-Jar. Unresolved dependencies
    /// must come from elsewhere: the game, the loader, or other mod files.
    /// </summary>
    [MemberNotNullWhen(true, nameof(ProviderJar), nameof(Provider))]
    public bool IsResolved => Provider is not null;

    /// <inheritdoc />
    public override string ToString() =>
        $"{Mod} -> {Dependency}{(IsResolved ? $" (provided by {Provider} in {ProviderJar.Path})" : "")}";
}
