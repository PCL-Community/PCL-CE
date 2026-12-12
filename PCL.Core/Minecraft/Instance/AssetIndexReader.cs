using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using PCL.Core.IO;
using PCL.Core.IO.Download;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Instance;

public sealed record ClientJarPlan(
    string LocalPath,
    string? Url,
    FileExpectation Expectation);

public sealed record AssetIndexPlan(
    string Id,
    string LocalPath,
    string? Url,
    FileExpectation Expectation,
    bool Virtual,
    bool MapToResources);

public sealed record AssetObjectPlan(
    string SourcePath,
    string LocalPath,
    string Url,
    FileExpectation Expectation);

public sealed record ExtraFilePlan(
    string Name,
    string LocalPath,
    IReadOnlyList<string> Urls,
    FileExpectation Expectation);

public sealed record GameFilePlan(
    ClientJarPlan? ClientJar,
    IReadOnlyList<LibraryPlan> Libraries,
    AssetIndexPlan? AssetIndex,
    IReadOnlyList<AssetObjectPlan> Assets,
    IReadOnlyList<ExtraFilePlan> ExtraFiles);

/// <summary>读取资源索引并生成资源对象文件计划。</summary>
public sealed class AssetIndexReader
{
    public static AssetIndexPlan ReadIndexPlan(MinecraftInstance instance)
    {
        var indexNode = instance.Json["assetIndex"];
        var id = indexNode?["id"]?.ToString() ?? instance.Json["assets"]?.ToString();
        if (string.IsNullOrEmpty(id))
            id = "legacy";

        if (!Files.IsSafeRelativePath(id) || id.Contains('/') || id.Contains('\\'))
            throw new InvalidDataException($"无效的资源索引 ID：{id}");

        var localPath = Path.Combine(instance.AssetsDirectory, "indexes", $"{id}.json");
        var url = indexNode?["url"]?.ToString();
        if (string.IsNullOrEmpty(url) && id == "legacy")
            url = "https://launchermeta.mojang.com/mc-staging/assets/legacy/"
                + "c0fd82e8ce9fbc93119e40d96d5a4e62cfa3f729/legacy.json";
        var size = _Long(indexNode?["size"]);
        var sha1 = indexNode?["sha1"]?.ToString();
        return new AssetIndexPlan(
            id,
            localPath,
            url,
            new FileExpectation(size, sha1, IsJson: true)
            {
                ValidateJson = ValidateIndex
            },
            false,
            false);
    }

    internal static void ValidateIndex(JsonNode? root)
    {
        var objects = _GetObjects(root);
        var mapped = _UsesMappedPaths(root!);
        foreach (var (path, node) in objects)
            _ReadEntry(path, node, mapped);
    }

    private static JsonObject _GetObjects(JsonNode? root)
    {
        return root is JsonObject index && index["objects"] is JsonObject objects
            ? objects
            : throw new InvalidDataException("资源索引缺少 objects 对象");
    }

    private static bool _UsesMappedPaths(JsonNode root)
    {
        return root["map_to_resources"]?.GetValue<bool>() == true
            || root["virtual"]?.GetValue<bool>() == true;
    }

    private static (string Hash, long Size) _ReadEntry(string path, JsonNode? node, bool mapped)
    {
        return mapped && !Files.IsSafeRelativePath(path)
            ? throw new InvalidDataException($"无效的资源路径：{path}")
            : node is not JsonObject entry
            || entry["hash"] is not JsonValue value
            || !value.TryGetValue<string>(out var hash)
            || hash is not { Length: 40 }
            || hash.AsSpan().ContainsAnyExcept("0123456789abcdefABCDEF")
                ? throw new InvalidDataException($"资源 {path} 缺少有效的 SHA-1 哈希")
                : (hash.ToLowerInvariant(), _Long(entry["size"]));
    }

    public static IReadOnlyList<AssetObjectPlan> ReadObjects(
        MinecraftInstance instance,
        AssetIndexPlan indexPlan)
    {
        if (!File.Exists(indexPlan.LocalPath)) return [];
        try
        {
            var root = JsonCompat.ParseNode(Files.ReadAllTextOrEmpty(indexPlan.LocalPath));
            var objects = _GetObjects(root);

            var assetRoot = !_UsesMappedPaths(root)
                ? null
                : root["map_to_resources"]?.GetValue<bool>() == true
                    ? Path.Combine(instance.WorkingDirectory, "resources")
                    : Path.Combine(instance.AssetsDirectory, "virtual", "legacy");
            var result = new List<AssetObjectPlan>();

            foreach (var (sourcePath, node) in objects)
            {
                var (hash, size) = _ReadEntry(sourcePath, node, assetRoot is not null);
                var localPath = assetRoot is null
                    ? Path.Combine(instance.AssetsDirectory, "objects", hash[..2], hash)
                    : Path.GetFullPath(Path.Combine(assetRoot, sourcePath.Replace('\\', '/')));
                if (assetRoot is not null && !Files.IsPathWithinDirectory(localPath, assetRoot))
                    throw new InvalidDataException($"资源路径超出目标目录：{sourcePath}");

                result.Add(
                    new AssetObjectPlan(
                        sourcePath,
                        localPath,
                        $"https://resources.download.minecraft.net/{hash[..2]}/{hash}",
                        new FileExpectation(size, hash)));
            }

            return result;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Assets", $"读取资源索引失败：{indexPlan.LocalPath}");
            throw new InvalidDataException($"读取资源索引失败：{indexPlan.LocalPath}", ex);
        }
    }

    public static string BuildIndexUrl(MinecraftInstance instance)
    {
        return instance.Json["assetIndex"]?["url"]?.ToString() ?? string.Empty;
    }

    private static long _Long(JsonNode? node)
    {
        if (node is null) return -1L;
        return long.TryParse(node.ToString(), out var value) ? value : -1L;
    }
}