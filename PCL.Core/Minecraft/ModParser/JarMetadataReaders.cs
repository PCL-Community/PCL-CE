using System.Collections.Generic;
using PCL.Core.Minecraft.ModParser.Metadata;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>The built-in <see cref="IJarMetadataReader"/> implementations.</summary>
public static class JarMetadataReaders
{
    /// <summary><c>META-INF/MANIFEST.MF</c>: jar version, <c>ContainedDeps</c> and <c>Embedded-Dependencies-Mod</c>.</summary>
    public static IJarMetadataReader Manifest { get; } = new ManifestReader();

    /// <summary><c>fabric.mod.json</c>: Fabric and Legacy Fabric mods and their <c>jars</c>.</summary>
    public static IJarMetadataReader Fabric { get; } = new FabricModJsonReader();

    /// <summary><c>quilt.mod.json</c>: Quilt mods and their <c>quilt_loader.jars</c>.</summary>
    public static IJarMetadataReader Quilt { get; } = new QuiltModJsonReader();

    /// <summary><c>META-INF/jarjar/metadata.json</c>: Forge and NeoForge JarJar declarations.</summary>
    public static IJarMetadataReader JarJar { get; } = new JarJarMetadataReader();

    /// <summary><c>META-INF/neoforge.mods.toml</c>: NeoForge mods.</summary>
    public static IJarMetadataReader NeoForgeModsToml { get; } = new ModsTomlReader("META-INF/neoforge.mods.toml", ModLoader.NeoForge);

    /// <summary><c>META-INF/mods.toml</c>: Forge (and pre-20.5 NeoForge) mods.</summary>
    public static IJarMetadataReader ForgeModsToml { get; } = new ModsTomlReader("META-INF/mods.toml", ModLoader.Forge);

    /// <summary><c>mcmod.info</c>: Forge mods for Minecraft 1.12.2 and earlier.</summary>
    public static IJarMetadataReader ForgeMcModInfo { get; } = new McModInfoReader();

    /// <summary><c>META-INF/fml_cache_annotation.json</c>: legacy Forge <c>@Mod</c> annotations.</summary>
    public static IJarMetadataReader ForgeFmlCacheAnnotation { get; } = new FmlCacheAnnotationReader();

    /// <summary><c>litemod.json</c>: LiteLoader mods.</summary>
    public static IJarMetadataReader LiteLoader { get; } = new LiteModReader();

    /// <summary>
    /// All built-in readers. When two metadata files define the same mod id for the same loader, the first reader
    /// wins: <c>neoforge.mods.toml</c> over <c>mods.toml</c>, <c>mods.toml</c> over <c>mcmod.info</c>, and
    /// <c>mcmod.info</c> over <c>fml_cache_annotation.json</c>. An <c>mcmod.info</c> describing a LiteLoader mod of
    /// the same jar completes that mod rather than defining a Forge one.
    /// </summary>
    public static IReadOnlyList<IJarMetadataReader> All { get; } =
        [Manifest, Fabric, Quilt, JarJar, NeoForgeModsToml, ForgeModsToml, LiteLoader, ForgeMcModInfo, ForgeFmlCacheAnnotation];
}
