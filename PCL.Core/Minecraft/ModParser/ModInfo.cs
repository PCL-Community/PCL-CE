using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>A mod defined by a jar's own loader metadata.</summary>
/// <remarks>Equality compares every property, including the contents of the lists.</remarks>
public sealed record ModInfo
{
    /// <summary>The loader whose metadata defines the mod.</summary>
    public required ModLoader Loader { get; init; }

    /// <summary>The mod id (for LiteLoader, the mod <c>name</c>, which LiteLoader uses as its id).</summary>
    public required string Id { get; init; }

    /// <summary>The mod version, if declared.</summary>
    public string? Version { get; init; }

    /// <summary>The human-readable name, if declared.</summary>
    public string? Name { get; init; }

    /// <summary>The description, if declared.</summary>
    public string? Description { get; init; }

    /// <summary>The authors (for Quilt, all contributors), in declaration order.</summary>
    public IReadOnlyList<string> Authors { get; init; } = [];

    /// <summary>The homepage, if declared.</summary>
    public string? Url { get; init; }

    /// <summary>The relative path to the mod icon inside the archive, if declared.</summary>
    public string? IconPath { get; init; }

    /// <summary>The dependencies, incompatibilities and suggestions declared by the mod.</summary>
    public IReadOnlyList<ModDependency> Dependencies { get; init; } = [];

    /// <summary>Other mod ids this mod also provides (Fabric and Quilt <c>provides</c>).</summary>
    public IReadOnlyList<string> Provides { get; init; } = [];

    /// <inheritdoc />
    public bool Equals(ModInfo? other) =>
        other is not null
        && Loader == other.Loader
        && Id == other.Id
        && Version == other.Version
        && Name == other.Name
        && Description == other.Description
        && Url == other.Url
        && IconPath == other.IconPath
        && Authors.SequenceEqual(other.Authors)
        && Dependencies.SequenceEqual(other.Dependencies)
        && Provides.SequenceEqual(other.Provides);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Loader, Id, Version);

    /// <inheritdoc />
    public override string ToString() => $"{Loader}:{Id} {Version}".TrimEnd();
}
