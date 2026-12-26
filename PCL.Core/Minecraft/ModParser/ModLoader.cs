namespace PCL.Core.Minecraft.ModParser;

/// <summary>The mod loader whose metadata defines a mod.</summary>
public enum ModLoader
{
    /// <summary>Defined by <c>fabric.mod.json</c>.</summary>
    Fabric,

    /// <summary>
    /// Defined by <c>fabric.mod.json</c> for Legacy Fabric (Minecraft 1.13.2 and earlier): the mod depends on a
    /// <c>legacy-fabric-*</c> module or on such a Minecraft version.
    /// </summary>
    LegacyFabric,

    /// <summary>Defined by <c>quilt.mod.json</c>.</summary>
    Quilt,

    /// <summary>Defined by <c>META-INF/mods.toml</c> (Minecraft 1.13+) or <c>mcmod.info</c> (1.12.2 and earlier).</summary>
    Forge,

    /// <summary>
    /// Defined by <c>META-INF/neoforge.mods.toml</c>, or by a <c>META-INF/mods.toml</c> that depends on <c>neoforge</c>
    /// (NeoForge before 20.5).
    /// </summary>
    NeoForge,

    /// <summary>Defined by <c>litemod.json</c>.</summary>
    LiteLoader,
}
