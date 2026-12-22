namespace PCL.Core.Minecraft.ModParser;

/// <summary>Collects what <see cref="IJarMetadataReader"/> implementations discover in a jar.</summary>
public interface IJarMetadataSink
{
    /// <summary>Reports a mod defined by the jar.</summary>
    void AddMod(ModInfo modInfo);

    /// <summary>Reports a nested jar. Declaring the same path again merges the declarations.</summary>
    /// <param name="path">The entry path of the nested jar inside the current jar.</param>
    /// <param name="source">The mechanism that declares it.</param>
    /// <param name="artifact">Maven coordinates, when the declaration provides them.</param>
    void AddNestedJar(string path, JarInJarSource source, MavenArtifact? artifact = null);

    /// <summary>
    /// Reports the version of the jar itself (<c>Implementation-Version</c>), used to resolve the
    /// <c>${file.jarVersion}</c> placeholder of Forge and NeoForge mod versions.
    /// </summary>
    void SetJarVersion(string version);
}
