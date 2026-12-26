using System.IO.Compression;
using PCL.Core.IO;

namespace PCL;

/// <summary>
/// 按需从本地压缩包（Mod / 资源包 / 光影 / 数据包）中提取图标并缓存到临时图片目录。
/// 仅在未能从在线缓存获得图标时使用，避免批量扫描模组时的额外解压缩开销。
/// </summary>
internal static class LocalArchiveIconExtractor
{
    public static string? TryExtractIcon(string archivePath, bool isModArchive)
    {
        try
        {
            using var stream = new FileStream(
                archivePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            var iconEntry = isModArchive
                ? FindModIconEntry(archive) ?? FindEntryIgnoreLeadingSlash(archive, "pack.png")
                : FindEntryIgnoreLeadingSlash(archive, "pack.png");

            if (iconEntry is null || iconEntry.Length <= 0)
                return null;

            var archiveStamp = File.GetLastWriteTimeUtc(archivePath).Ticks;
            var md5 = LauncherCommon.GetStringMd5(
                $"{archivePath}|{stream.Length}|{archiveStamp}|{iconEntry.Length}|{iconEntry.CompressedLength}");
            var targetPath = Path.Combine(LauncherPaths.Temp, "Cache", "Images", $"{md5}.png");
            if (File.Exists(targetPath))
                return targetPath;

            using var entryStream = iconEntry.Open();
            Files.WriteAllStream(targetPath, entryStream);
            return targetPath;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"提取压缩包图标失败（{archivePath}）", LauncherLogLevel.Developer);
            return null;
        }
    }

    private static ZipArchiveEntry? FindModIconEntry(ZipArchive archive)
    {
        var iconPath =
            TryReadJsonIcon(archive, "fabric.mod.json", static root => ReadIconNode(root, "icon"))
            ?? TryReadJsonIcon(archive, "quilt.mod.json", static root =>
            {
                if (!root.TryGetProperty("quilt_loader", out var loader))
                    return null;
                if (loader.TryGetProperty("metadata", out var metadata)
                    && ReadIconNode(metadata, "icon") is { } metaIcon)
                    return metaIcon;
                return ReadIconNode(loader, "icon");
            })
            ?? TryReadTomlLogoFile(archive, "META-INF/neoforge.mods.toml")
            ?? TryReadTomlLogoFile(archive, "META-INF/mods.toml")
            ?? TryReadMcModInfoLogoFile(archive);

        return iconPath is null ? null : FindEntryIgnoreLeadingSlash(archive, iconPath);
    }

    private static ZipArchiveEntry? FindEntryIgnoreLeadingSlash(ZipArchive archive, string path)
    {
        var normalized = path.Trim().TrimStart('/').Replace('\\', '/');
        return string.IsNullOrEmpty(normalized) ? null : archive.GetEntry(normalized);
    }

    private static string? TryReadJsonIcon(
        ZipArchive archive,
        string entryPath,
        Func<JsonElement, string?> selector)
    {
        var entry = archive.GetEntry(entryPath);
        if (entry is null || entry.Length is <= 0 or > 4 * 1024 * 1024)
            return null;

        try
        {
            using var stream = entry.Open();
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? selector(doc.RootElement)
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadMcModInfoLogoFile(ZipArchive archive)
    {
        var entry = archive.GetEntry("mcmod.info");
        if (entry is null || entry.Length is <= 0 or > 4 * 1024 * 1024)
            return null;

        try
        {
            using var stream = entry.Open();
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                return ReadIconNode(root[0], "logoFile");

            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("modList", out var modList)
                && modList.ValueKind == JsonValueKind.Array
                && modList.GetArrayLength() > 0)
                return ReadIconNode(modList[0], "logoFile");

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadTomlLogoFile(ZipArchive archive, string entryPath)
    {
        var entry = archive.GetEntry(entryPath);
        if (entry is null || entry.Length is <= 0 or > 4 * 1024 * 1024)
            return null;

        try
        {
            using var reader = new StreamReader(entry.Open());
            while (reader.ReadLine() is { } rawLine)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                if (!line.StartsWith("logoFile", StringComparison.Ordinal))
                    continue;

                var eq = line.IndexOf('=');
                if (eq < 0)
                    continue;

                if (!line[..eq].Trim().Equals("logoFile", StringComparison.Ordinal))
                    continue;

                var rawValue = line[(eq + 1)..].Trim();
                if (rawValue.Length >= 2 && rawValue[0] is '"' or '\'')
                {
                    var quote = rawValue[0];
                    var closeIdx = rawValue.IndexOf(quote, 1);
                    if (closeIdx > 1)
                        rawValue = rawValue[1..closeIdx].Trim();
                    else
                        continue;
                }
                else
                {
                    var commentIdx = rawValue.IndexOf('#');
                    if (commentIdx >= 0)
                        rawValue = rawValue[..commentIdx].Trim();
                }

                return string.IsNullOrWhiteSpace(rawValue) ? null : rawValue;
            }
        }
        catch
        {
            // 忽略损坏的 TOML 图标声明
        }

        return null;
    }

    private static string? ReadIconNode(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object
            || !obj.TryGetProperty(propertyName, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.String)
        {
            var value = prop.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        if (prop.ValueKind == JsonValueKind.Object)
        {
            string? best = null;
            var bestSize = -1;
            foreach (var sizeProp in prop.EnumerateObject())
            {
                if (sizeProp.Value.ValueKind != JsonValueKind.String)
                    continue;

                var val = sizeProp.Value.GetString();
                if (string.IsNullOrWhiteSpace(val))
                    continue;

                var parsedSize = int.TryParse(sizeProp.Name, out var s) ? s : 0;
                if (best is null || parsedSize >= bestSize)
                {
                    best = val.Trim();
                    bestSize = parsedSize;
                }
            }

            return best;
        }

        return null;
    }
}
