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
                .Where(file => Matches(file, target))
                .OrderByDescending(file => file.ReleaseDate)
        ];
    }

    public bool HasCompatible(IEnumerable<Comp.CompFile>? files, string? minecraftName)
    {
        if (files is null || string.IsNullOrEmpty(minecraftName))
            return false;

        var target = normalizer.Normalize(minecraftName);
        return files.Any(file => Matches(file, target));
    }

    public Comp.CompFile? FindLatest(IEnumerable<Comp.CompFile>? files, string? minecraftName)
    {
        if (files is null || string.IsNullOrEmpty(minecraftName))
            return null;

        var target = normalizer.Normalize(minecraftName);
        Comp.CompFile? latest = null;
        foreach (var file in files)
            if ((latest is null || file.ReleaseDate > latest.ReleaseDate) && Matches(file, target))
                latest = file;
        return latest;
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

    private bool Matches(Comp.CompFile file, string target)
    {
        return Matches(file.GameVersions, target) || Matches(file.RawGameVersions, target);
    }

    private bool Matches(List<string> versions, string target)
    {
        return versions.Any(t => string.Equals(
            normalizer.Normalize(t),
            target,
            StringComparison.OrdinalIgnoreCase));
    }
}