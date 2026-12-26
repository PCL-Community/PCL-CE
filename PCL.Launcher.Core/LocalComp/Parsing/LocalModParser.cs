using System.Collections.Frozen;
using PCL.Core.Minecraft.ModParser;
using CompLoaderType = PCL.Comp.CompLoaderType;

namespace PCL;

/// <summary>
/// 基于 <see cref="PCL.Core.Minecraft.ModParser"/> 的本地模组与 Jar-in-Jar 解析服务。
/// 负责集中配置解析器、并发批量解析以及将 <see cref="JarNode"/> 投影为启动器所需的模组摘要信息。
/// </summary>
public static class LocalModParser
{
    /// <summary>包含递归 Jar-in-Jar 解析的共享线程安全解析器。</summary>
    public static IJarParser FullParser => JarParser.Default;

    /// <summary>仅解析根文件自身模组信息的共享线程安全解析器（不读取内嵌 Jar）。</summary>
    public static IJarParser ShallowParser { get; } = new JarParser(
        JarParserOptions.Default with
        {
            ScanNestedJars = false
        });

    /// <summary>解析单个本地模组文件（含 JiJ 树）。</summary>
    public static JarNode Parse(string path, CancellationToken cancellationToken = default)
        => FullParser.Parse(path, cancellationToken);

    /// <summary>并发批量解析多个本地模组文件（含 JiJ 树），单文件失败不会中断整批解析。</summary>
    public static Task<IReadOnlyList<JarParseResult>> ParseManyAsync(
        IEnumerable<string> paths,
        int? maxDegreeOfParallelism = null,
        CancellationToken cancellationToken = default)
        => FullParser.ParseManyAsync(paths, maxDegreeOfParallelism, cancellationToken);

    /// <summary>从多个模组声明中选择最符合当前实例加载器的主模组。</summary>
    public static ModInfo? SelectPrimaryMod(
        IReadOnlyList<ModInfo> mods,
        IReadOnlyList<CompLoaderType>? preferredLoaders = null)
    {
        if (mods.Count == 0)
            return null;

        if (preferredLoaders is { Count: > 0 })
        {
            foreach (var preferred in preferredLoaders)
            {
                var exact = mods.FirstOrDefault(mod => MatchesLoaderExact(mod.Loader, preferred));
                if (exact is not null)
                    return exact;
            }

            foreach (var preferred in preferredLoaders)
            {
                var compatible = mods.FirstOrDefault(mod => MatchesLoaderCompatible(mod.Loader, preferred));
                if (compatible is not null)
                    return compatible;
            }
        }

        return mods.FirstOrDefault(static mod => !string.IsNullOrWhiteSpace(mod.Name)) ?? mods[0];
    }

    /// <summary>将解析得到的 <see cref="JarNode"/> 投影为本地资源展示与依赖检查所需的摘要。</summary>
    public static ParsedModSummary Summarize(
        JarNode jar,
        IReadOnlyList<CompLoaderType>? preferredLoaders = null)
    {
        ArgumentNullException.ThrowIfNull(jar);

        var links = jar.GetDependencyLinks();
        var primary = SelectPrimaryMod(jar.Mods, preferredLoaders);
        if (primary is null)
            return new ParsedModSummary(
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                FrozenDictionary<string, string?>.Empty,
                links,
                []);

        var modId = SanitizeModId(primary.Id)
            ?? jar.Mods.Select(static mod => SanitizeModId(mod.Id)).FirstOrDefault(static id => id is not null);
        var name = SanitizeName(primary.Name)
            ?? jar.Mods.Select(static mod => SanitizeName(mod.Name)).FirstOrDefault(static n => n is not null);
        var version = SanitizeVersion(primary.Version)
            ?? jar.Mods.Select(static mod => SanitizeVersion(mod.Version)).FirstOrDefault(static v => v is not null);
        var description = TrimOrNull(primary.Description)
            ?? jar.Mods.Select(static mod => TrimOrNull(mod.Description)).FirstOrDefault(static d => d is not null);
        var authors = JoinAuthors(primary.Authors)
            ?? jar.Mods.Select(static mod => JoinAuthors(mod.Authors)).FirstOrDefault(static a => a is not null);
        var url = SanitizeHttpUrl(primary.Url)
            ?? jar.Mods.Select(static mod => SanitizeHttpUrl(mod.Url)).FirstOrDefault(static u => u is not null);

        var externalDeps = CollectExternalDependencies(jar, primary, links);
        var loaders = jar.Mods.Select(static mod => mod.Loader).Distinct().ToArray();

        return new ParsedModSummary(
            primary,
            modId,
            name,
            version,
            description,
            authors,
            url,
            externalDeps,
            links,
            loaders);
    }

    public static CompLoaderType ToCompLoaderType(ModLoader loader) => loader switch
    {
        ModLoader.Fabric or ModLoader.LegacyFabric => CompLoaderType.Fabric,
        ModLoader.Quilt => CompLoaderType.Quilt,
        ModLoader.Forge => CompLoaderType.Forge,
        ModLoader.NeoForge => CompLoaderType.NeoForge,
        ModLoader.LiteLoader => CompLoaderType.LiteLoader,
        _ => CompLoaderType.Any
    };

    public static string ToLoaderName(ModLoader loader) => loader switch
    {
        ModLoader.Fabric => "Fabric",
        ModLoader.LegacyFabric => "LegacyFabric",
        ModLoader.Quilt => "Quilt",
        ModLoader.Forge => "Forge",
        ModLoader.NeoForge => "NeoForge",
        ModLoader.LiteLoader => "LiteLoader",
        _ => loader.ToString()
    };

    public static string ToDisplayName(ModLoader loader) => loader switch
    {
        ModLoader.LegacyFabric => "Legacy Fabric",
        _ => ToLoaderName(loader)
    };

    public static string FormatJarInJarSource(JarInJarSource source)
    {
        if (source == JarInJarSource.None)
            return string.Empty;

        var parts = new List<string>(4);
        if (source.HasFlag(JarInJarSource.Fabric))
            parts.Add("Fabric");
        if (source.HasFlag(JarInJarSource.Quilt))
            parts.Add("Quilt");
        if (source.HasFlag(JarInJarSource.JarJar))
            parts.Add("JarJar");
        if (source.HasFlag(JarInJarSource.Manifest))
            parts.Add("Manifest");
        return string.Join("/", parts);
    }

    private static bool MatchesLoaderExact(ModLoader modLoader, CompLoaderType compLoader) => compLoader switch
    {
        CompLoaderType.Fabric => modLoader is ModLoader.Fabric or ModLoader.LegacyFabric,
        CompLoaderType.Quilt => modLoader == ModLoader.Quilt,
        CompLoaderType.Forge => modLoader == ModLoader.Forge,
        CompLoaderType.NeoForge => modLoader == ModLoader.NeoForge,
        CompLoaderType.LiteLoader => modLoader == ModLoader.LiteLoader,
        _ => false
    };

    private static bool MatchesLoaderCompatible(ModLoader modLoader, CompLoaderType compLoader) => compLoader switch
    {
        CompLoaderType.Quilt => modLoader is ModLoader.Fabric or ModLoader.LegacyFabric,
        _ => false
    };

    private static bool IsSameLoaderFamily(ModLoader left, ModLoader right)
    {
        return FamilyOf(left) == FamilyOf(right);

        static int FamilyOf(ModLoader loader) => loader switch
        {
            ModLoader.Fabric or ModLoader.LegacyFabric or ModLoader.Quilt => 0,
            ModLoader.Forge or ModLoader.NeoForge => 1,
            _ => 2
        };
    }

    private static Dictionary<string, string?> CollectExternalDependencies(
        JarNode root,
        ModInfo primary,
        IReadOnlyList<DependencyLink> links)
    {
        var deps = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var link in links)
        {
            if (link.IsResolved
                || link.Dependency.Kind != DependencyKind.Required
                || link.Dependency.Side == DependencySide.Server)
                continue;

            // 多加载器单文件时，仅汇总与主模组同一加载器家族的依赖，避免把 NeoForge 依赖混入 Fabric 等。
            if (ReferenceEquals(link.Jar, root))
            {
                if (!ReferenceEquals(link.Mod, primary) && link.Mod.Loader != primary.Loader)
                    continue;
            }
            else if (!IsSameLoaderFamily(link.Mod.Loader, primary.Loader))
            {
                continue;
            }

            var depId = link.Dependency.ModId.Trim();
            if (depId.Length < 2
                || IsPlaceholder(depId)
                || DependencyIds.IsLoaderId(depId)
                || string.Equals(depId, primary.Id, StringComparison.OrdinalIgnoreCase))
                continue;

            var version = SanitizeDependencyRange(link.Dependency.VersionRange);
            if (!deps.TryAdd(depId, version))
                deps[depId] ??= version;
        }

        return deps;
    }

    private static string? SanitizeModId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Length <= 1
            || IsPlaceholder(trimmed)
            || trimmed.Equals("name", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("modid", StringComparison.OrdinalIgnoreCase))
            return null;

        return trimmed;
    }

    private static string? SanitizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Length <= 1
            || IsPlaceholder(trimmed)
            || trimmed.Equals("name", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("modname", StringComparison.OrdinalIgnoreCase))
            return null;

        return trimmed;
    }

    private static string? SanitizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return IsPlaceholder(trimmed) ? null : trimmed;
    }

    private static string? SanitizeDependencyRange(string? range)
    {
        if (string.IsNullOrWhiteSpace(range))
            return null;

        var trimmed = range.Trim();
        if (trimmed == "*" || IsPlaceholder(trimmed))
            return null;

        return trimmed;
    }

    private static string? TrimOrNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= 2 ? null : trimmed;
    }

    private static string? JoinAuthors(IReadOnlyList<string> authors)
    {
        if (authors.Count == 0)
            return null;

        var valid = authors.Where(static a => !string.IsNullOrWhiteSpace(a)).Select(static a => a.Trim());
        var joined = string.Join(", ", valid);
        return joined.Length == 0 ? null : joined;
    }

    private static string? SanitizeHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        var trimmed = url.Trim();
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? trimmed
            : null;
    }

    private static bool IsPlaceholder(string value)
        => value.Contains("${", StringComparison.Ordinal)
            || (value.StartsWith('@') && value.EndsWith('@'));
}

/// <summary>从 <see cref="JarNode"/> 投影出的本地模组摘要信息。</summary>
public sealed record ParsedModSummary(
    ModInfo? PrimaryMod,
    string? ModId,
    string? Name,
    string? Version,
    string? Description,
    string? Authors,
    string? Url,
    IReadOnlyDictionary<string, string?> ExternalDependencies,
    IReadOnlyList<DependencyLink> DependencyLinks,
    IReadOnlyList<ModLoader> Loaders);
