using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser.Resolution;

/// <summary>A nested jar declared by its parent's metadata.</summary>
internal readonly record struct NestedJarDeclaration(
    string Path,
    JarInJarSource Source,
    MavenArtifact? Artifact);

/// <summary>Accumulates what the metadata readers report for one jar.</summary>
internal sealed class JarMetadataCollector : IJarMetadataSink
{
    private const string JarVersionPlaceholder = "${file.jarVersion}";
    private const string McModInfoEntry = "mcmod.info";
    private const string FmlCacheAnnotationEntry = "META-INF/fml_cache_annotation.json";
    private string? _jarVersion;

    private List<ModInfo>? _mods;
    private Dictionary<string, int>? _nestedIndices;
    private List<NestedJarDeclaration>? _nestedJars;
    private List<JarProblem>? _problems;

    public IReadOnlyList<NestedJarDeclaration> NestedJars =>
        _nestedJars ?? (IReadOnlyList<NestedJarDeclaration>)[];

    public IReadOnlyList<JarProblem> Problems => _problems ?? (IReadOnlyList<JarProblem>)[];

    /// <summary>The metadata entry being read, set before each reader runs.</summary>
    public string? CurrentEntry { get; set; }

    public void AddMod(ModInfo modInfo)
    {
        ArgumentNullException.ThrowIfNull(modInfo);
        _mods ??= new List<ModInfo>(1);

        switch (CurrentEntry)
        {
            // LiteLoader mods often ship an mcmod.info that only describes them (they contain no
            // Forge @Mod): it completes the LiteLoader mod instead of defining a Forge one.
            case McModInfoEntry:
            {
                var liteMod = FindMod(_mods, ModLoader.LiteLoader, modInfo.Id);
                if (liteMod >= 0)
                {
                    var existing = _mods[liteMod];
                    _mods[liteMod] = existing with
                    {
                        Description = existing.Description ?? modInfo.Description,
                        Url = existing.Url ?? modInfo.Url,
                        IconPath = existing.IconPath ?? modInfo.IconPath,
                        Authors = existing.Authors.Count > 0 ? existing.Authors : modInfo.Authors
                    };
                    return;
                }

                break;
            }
            // Legacy Forge mods declare display metadata in mcmod.info and runtime dependencies in
            // @Mod annotations (META-INF/fml_cache_annotation.json): merge annotation dependencies
            // without overriding mcmod.info display fields.
            case FmlCacheAnnotationEntry:
            {
                var forgeMod = FindMod(_mods, ModLoader.Forge, modInfo.Id);
                if (forgeMod >= 0)
                {
                    var existing = _mods[forgeMod];
                    _mods[forgeMod] = existing with
                    {
                        Name = existing.Name ?? modInfo.Name,
                        Version = existing.Version ?? modInfo.Version,
                        Dependencies = _MergeDependencies(
                            existing.Dependencies,
                            modInfo.Dependencies)
                    };
                    return;
                }

                break;
            }
        }

        _mods.Add(modInfo);
        return;

        static int FindMod(List<ModInfo> mods, ModLoader loader, string id)
        {
            for (var i = 0; i < mods.Count; i++)
                if (mods[i].Loader == loader && mods[i].Id == id)
                    return i;

            return -1;
        }
    }

    public void AddNestedJar(string path, JarInJarSource source, MavenArtifact? artifact = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        path = path.Trim().TrimStart('/');
        if (path.Length == 0) return;

        _nestedJars ??= new List<NestedJarDeclaration>(1);
        if (_nestedIndices is null && _nestedJars.Count >= 8)
        {
            _nestedIndices = new Dictionary<string, int>(_nestedJars.Count, StringComparer.Ordinal);
            for (var i = 0; i < _nestedJars.Count; i++)
                _nestedIndices.Add(_nestedJars[i].Path, i);
        }

        if (_nestedIndices is not null)
        {
            if (_nestedIndices.TryGetValue(path, out var index))
            {
                Merge(index);
                return;
            }

            _nestedIndices.Add(path, _nestedJars.Count);
        }
        else
        {
            for (var i = 0; i < _nestedJars.Count; i++)
                if (_nestedJars[i].Path == path)
                {
                    Merge(i);
                    return;
                }
        }

        _nestedJars.Add(new NestedJarDeclaration(path, source, artifact));
        return;

        void Merge(int index)
        {
            var existing = _nestedJars[index];
            _nestedJars[index] = existing with
            {
                Source = existing.Source | source,
                Artifact = existing.Artifact ?? artifact
            };
        }
    }

    public void SetJarVersion(string version)
    {
        _jarVersion ??= version;
    }

    private static IReadOnlyList<ModDependency> _MergeDependencies(
        IReadOnlyList<ModDependency> primary,
        IReadOnlyList<ModDependency> secondary)
    {
        if (secondary.Count == 0) return primary;

        if (primary.Count == 0) return secondary;

        List<ModDependency> merged =
        [
            with(primary.Count + secondary.Count),
            .. primary
        ];
        foreach (var dep in secondary)
        {
            var existingIndex = merged.FindIndex(d =>
                string.Equals(d.ModId, dep.ModId, StringComparison.OrdinalIgnoreCase)
                && d.Kind == dep.Kind
                && d.Side == dep.Side);
            if (existingIndex < 0)
                merged.Add(dep);
            else if (merged[existingIndex].VersionRange is null && dep.VersionRange is not null)
                merged[existingIndex] = merged[existingIndex] with
                {
                    VersionRange = dep.VersionRange
                };
        }

        return merged;
    }

    public void AddProblem(JarProblemKind kind, string entryPath, string message)
    {
        (_problems ??= []).Add(new JarProblem(kind, entryPath, message));
    }

    /// <summary>
    /// The reported mods, one per loader and id (the first reported wins), with version
    /// placeholders (such as <c>${file.jarVersion}</c>, <c>${version}</c> or <c>@VERSION@</c>)
    /// resolved from the jar version. Jars often describe the same mod in several files, such as
    /// <c>mods.toml</c> and <c>neoforge.mods.toml</c>.
    /// </summary>
    public IReadOnlyList<ModInfo> GetMods()
    {
        if (_mods is null) return [];

        if (_mods.Count == 1)
        {
            var mod = _mods[0];
            if (_jarVersion is not null && _IsVersionPlaceholder(mod.Version))
                _mods[0] = mod with
                {
                    Version = _jarVersion
                };

            return _mods;
        }

        var mods = new List<ModInfo>(_mods.Count);
        foreach (var mod in _mods.Where(mod =>
                     !mods.Exists(m => m.Loader == mod.Loader && m.Id == mod.Id)))
            mods.Add(
                _jarVersion is not null && _IsVersionPlaceholder(mod.Version)
                    ? mod with
                    {
                        Version = _jarVersion
                    }
                    : mod);

        return mods;
    }

    private static bool _IsVersionPlaceholder(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;

        var trimmed = version.Trim();
        return trimmed == JarVersionPlaceholder
            || trimmed.Contains("${", StringComparison.Ordinal)
            || (trimmed.Length > 2 && trimmed.StartsWith('@') && trimmed.EndsWith('@'));
    }
}