namespace PCL.Core.Minecraft.ModParser;

/// <summary>How strongly a mod relates to one of its dependencies.</summary>
public enum DependencyKind
{
    /// <summary>
    /// Must be present: Fabric/Quilt <c>depends</c>, Forge <c>mandatory=true</c> / NeoForge <c>type="required"</c>,
    /// LiteLoader <c>dependsOn</c> / <c>requiredAPIs</c>, <c>mcmod.info</c> <c>requiredMods</c>.
    /// </summary>
    Required,

    /// <summary>Should be present; loaders warn otherwise: Fabric <c>recommends</c>.</summary>
    Recommended,

    /// <summary>
    /// Used when present: Fabric <c>suggests</c>, Quilt <c>optional</c> dependencies, Forge <c>mandatory=false</c> /
    /// NeoForge <c>type="optional"</c>, <c>mcmod.info</c> <c>dependencies</c> (load order only).
    /// </summary>
    Optional,

    /// <summary>Works badly together; loaders warn: Fabric <c>conflicts</c>, NeoForge <c>type="discouraged"</c>.</summary>
    Discouraged,

    /// <summary>Must not be present: Fabric/Quilt <c>breaks</c>, NeoForge <c>type="incompatible"</c>.</summary>
    Incompatible,
}
