using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using PCL.Core.Minecraft.ModParser.Resolution;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>A jar and the jars nested in it: the root mod file, or a Jar-in-Jar dependency.</summary>
/// <remarks>Instances are immutable and safe to share across threads.</remarks>
[DebuggerDisplay("{ToString(),nq}")]
public sealed class JarNode
{
    private int _siblingIndex;

    internal JarNode(
        string path,
        long size,
        JarInJarSource source,
        MavenArtifact? artifact,
        IReadOnlyList<ModInfo> mods,
        IReadOnlyList<JarNode> nestedJars,
        IReadOnlyList<JarProblem> problems)
    {
        Path = path;
        Size = size;
        Source = source;
        Artifact = artifact;
        Mods = mods;
        NestedJars = nestedJars;
        Problems = problems;
        for (var i = 0; i < nestedJars.Count; i++)
        {
            var nested = nestedJars[i];
            nested.Parent = this;
            nested._siblingIndex = i;
            DescendantCount += 1 + nested.DescendantCount;
        }
    }

    /// <summary>
    /// The file path for the root; the entry path inside <see cref="Parent" /> for a
    /// nested jar.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// The location including all ancestors, for example
    /// <c>mods/a.jar!/META-INF/jars/b.jar</c>.
    /// </summary>
    public string FullPath => Parent is null ? Path : $"{Parent.FullPath}!/{Path}";

    /// <summary>The jar that embeds this one, or <see langword="null" /> for the root.</summary>
    public JarNode? Parent { get; private set; }

    /// <summary>The nesting depth: 0 for the root, 1 for its nested jars, and so on.</summary>
    public int Depth => Parent is null ? 0 : Parent.Depth + 1;

    /// <summary>The uncompressed size of the jar in bytes.</summary>
    public long Size { get; }

    public int DescendantCount { get; }

    public bool HasPackIcon { get; internal init; }

    /// <summary>
    /// How <see cref="Parent" /> declares this jar; <see cref="JarInJarSource.None" />
    /// for the root.
    /// </summary>
    public JarInJarSource Source { get; }

    /// <summary>Maven coordinates from the declaration, when available (JarJar).</summary>
    public MavenArtifact? Artifact { get; }

    /// <summary>
    /// The mods this jar defines through its own loader metadata. Empty for plain
    /// libraries.
    /// </summary>
    public IReadOnlyList<ModInfo> Mods { get; }

    /// <summary>
    /// The jars this jar embeds, in declaration order. Always empty when
    /// <see cref="JarParserOptions.ScanNestedJars" /> is <see langword="false" />.
    /// </summary>
    public IReadOnlyList<JarNode> NestedJars { get; }

    /// <summary>Non-fatal problems found while inspecting this jar.</summary>
    public IReadOnlyList<JarProblem> Problems { get; }

    /// <summary>All nested jars at any depth, in depth-first pre-order, excluding this one.</summary>
    public IEnumerable<JarNode> Descendants()
    {
        var parent = this;
        var index = 0;
        while (true)
            if (index < parent.NestedJars.Count)
            {
                var child = parent.NestedJars[index++];
                yield return child;
                if (child.NestedJars.Count > 0)
                {
                    parent = child;
                    index = 0;
                }
            }
            else if (ReferenceEquals(parent, this))
            {
                yield break;
            }
            else
            {
                index = parent._siblingIndex + 1;
                parent = parent.Parent!;
            }
    }

    /// <summary>This jar followed by all its nested jars, in depth-first pre-order.</summary>
    public IEnumerable<JarNode> DescendantsAndSelf()
    {
        return Descendants().Prepend(this);
    }

    /// <summary>
    /// Links every dependency of every mod in this jar and its nested jars to the mod in
    /// the same tree that provides it, typically through Jar-in-Jar. Unresolved links name what
    /// must come from elsewhere.
    /// </summary>
    /// <remarks>
    /// A provider matches by mod id or <see cref="ModInfo.Provides" />, within the same
    /// loader family (Fabric, Legacy Fabric and Quilt; Forge and NeoForge; LiteLoader). Among
    /// several, the same loader wins, then the closest jar nested in the dependent's own jar, then
    /// the first in tree order. Version ranges are reported, not evaluated.
    /// </remarks>
    public IReadOnlyList<DependencyLink> GetDependencyLinks()
    {
        return DependencyLinker.Link(this);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return Mods.Count == 0 ? Path : $"{Path} [{string.Join(", ", Mods)}]";
    }
}