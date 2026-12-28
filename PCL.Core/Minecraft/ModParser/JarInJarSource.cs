using System;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>The mechanisms that declare a nested jar. A jar declared by several mechanisms combines their flags.</summary>
[Flags]
public enum JarInJarSource
{
    /// <summary>Not declared: the root jar, or a nested jar found by <see cref="JarParserOptions.IncludeUndeclaredJars"/>.</summary>
    None = 0,

    /// <summary>The <c>jars</c> array of <c>fabric.mod.json</c> (Fabric and Legacy Fabric).</summary>
    Fabric = 1 << 0,

    /// <summary>The <c>quilt_loader.jars</c> array of <c>quilt.mod.json</c>.</summary>
    Quilt = 1 << 1,

    /// <summary><c>META-INF/jarjar/metadata.json</c>, used by Forge (1.18.2+) and NeoForge.</summary>
    JarJar = 1 << 2,

    /// <summary>
    /// A <c>META-INF/MANIFEST.MF</c> attribute: <c>ContainedDeps</c> (Forge 1.12.2 and earlier) or
    /// <c>Embedded-Dependencies-Mod</c> (Sinytra Connector).
    /// </summary>
    Manifest = 1 << 3,
}
