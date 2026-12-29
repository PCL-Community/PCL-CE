using PCL.Core.Minecraft.ModParser;

namespace PCL;

/// <summary>
/// 按需从本地压缩包（Mod / 资源包 / 光影 / 数据包）中提取图标并缓存到临时图片目录。 复用
/// <see cref="JarParser.TryExtractEntry" /> 的零分配中央目录扫描，避免重复解析元数据与 <c>ZipArchive</c> 分配开销。
/// </summary>
internal static class LocalArchiveIconExtractor
{
    private const int MaxIconSize = 8 * 1024 * 1024;
    private static readonly string[] PackIconOnly = ["pack.png"];

    public static string? TryExtractIcon(string archivePath, bool isModArchive)
    {
        if (!isModArchive)
            return TryExtractIcon(archivePath, PackIconOnly);

        try
        {
            var jar = LocalModParser.ShallowParser.Parse(archivePath);
            var candidates = CollectCandidates(jar.Mods);
            return candidates.Count == 0 && !jar.HasPackIcon
                ? null
                : TryExtractIcon(archivePath, candidates);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"提取压缩包图标失败（{archivePath}）", LauncherLogLevel.Developer);
            return null;
        }
    }

    public static string? TryExtractIcon(string archivePath, IReadOnlyList<string> iconCandidates)
    {
        try
        {
            var candidates = BuildCandidateArray(iconCandidates);
            var archiveStamp = File.GetLastWriteTimeUtc(archivePath).Ticks;
            var cacheDir = Path.Combine(LauncherPaths.Temp, "Cache", "Images");

            return JarParser.TryExtractCachedEntry(
                archivePath,
                candidates,
                (archiveLength, uncompressedSize, compressedSize, crc32) =>
                {
                    var md5 = LauncherCommon.GetStringMd5(
                        $"{archivePath}|{archiveLength}|{archiveStamp}|{uncompressedSize}|{compressedSize}|{crc32:X8}");
                    return Path.Combine(cacheDir, $"{md5}.png");
                });
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"提取压缩包图标失败（{archivePath}）", LauncherLogLevel.Developer);
            return null;
        }
    }

    internal static IReadOnlyList<string> CollectCandidates(
        IReadOnlyList<ModInfo> mods,
        ModInfo? primary = null)
    {
        if (mods.Count == 0 && primary is null)
            return [];

        List<string>? list = null;
        Add(primary?.IconPath);
        foreach (var mod in mods)
            Add(mod.IconPath);

        return list is null ? [] : list;

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            var trimmed = path.Trim();
            list ??= new List<string>(2);
            if (!list.Contains(trimmed, StringComparer.Ordinal))
                list.Add(trimmed);
        }
    }

    private static string[] BuildCandidateArray(IReadOnlyList<string> iconCandidates)
    {
        if (iconCandidates.Count == 0 || ReferenceEquals(iconCandidates, PackIconOnly))
            return PackIconOnly;

        var hasPackPng = false;
        for (var i = 0; i < iconCandidates.Count; i++)
            if (string.Equals(iconCandidates[i], "pack.png", StringComparison.Ordinal))
            {
                hasPackPng = true;
                break;
            }

        var result = new string[hasPackPng ? iconCandidates.Count : iconCandidates.Count + 1];
        for (var i = 0; i < iconCandidates.Count; i++)
            result[i] = iconCandidates[i];

        if (!hasPackPng)
            result[iconCandidates.Count] = "pack.png";

        return result;
    }
}