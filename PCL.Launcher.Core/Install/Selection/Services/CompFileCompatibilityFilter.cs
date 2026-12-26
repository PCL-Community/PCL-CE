namespace PCL.Install.Selection;

/// <summary>筛选与格式化 Fabric API / Legacy Fabric API / OptiFabric 组件文件。</summary>
public sealed class CompFileCompatibilityFilter(IGameVersionNormalizer normalizer)
    : ICompFileCompatibilityFilter
{
    public IReadOnlyList<Comp.CompFile> FilterCompatible(
        IEnumerable<Comp.CompFile>? files,
        string? minecraftName)
    {
        if (files is null || string.IsNullOrEmpty(minecraftName))
            return [];

        var target = normalizer.Normalize(minecraftName);
        return
        [
            .. files
                .Where(file => file.GameVersions.Any(version =>
                        string.Equals(
                            normalizer.Normalize(version),
                            target,
                            StringComparison.OrdinalIgnoreCase))
                    || file.RawGameVersions.Any(version =>
                        string.Equals(
                            normalizer.Normalize(version),
                            target,
                            StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(file => file.ReleaseDate)
        ];
    }

    public string FormatFabricApiTitle(Comp.CompFile file, string? minecraftName)
    {
        var title = file.DisplayName ?? "";
        if (!title.StartsWith('[') && !string.IsNullOrEmpty(minecraftName))
            title = $"[{minecraftName}] {title}";
        return title.Replace("Fabric API ", "").Replace(" build ", ".").Trim();
    }

    public string FormatSelectedFabricApi(Comp.CompFile file, string? minecraftName)
    {
        var title = FormatFabricApiTitle(file, minecraftName);
        if (!title.StartsWith("[", StringComparison.Ordinal))
            return title;
        var end = title.IndexOf(']');
        return end >= 0 ? title[(end + 1)..].Trim() : title;
    }

    public string FormatLegacyFabricApiTitle(Comp.CompFile file)
    {
        return (file.DisplayName ?? "").Replace("Legacy Fabric API ", "");
    }

    public string FormatOptiFabricTitle(Comp.CompFile file)
    {
        return (file.DisplayName ?? "")
            .ToLowerInvariant()
            .Replace("optifabric-", "")
            .Replace(".jar", "")
            .Trim()
            .TrimStart('v');
    }
}
