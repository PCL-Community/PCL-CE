using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using PCL.Core.IO.Download;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Minecraft.Instance;

/// <summary>组装启动所需的文件计划。</summary>
public sealed class GameFilePlanner(
    MinecraftInstance instance,
    MinecraftVersionRuleEvaluator? rules = null)
{
    private readonly AssetIndexReader _assets = new();

    private readonly MinecraftVersionRuleEvaluator _rules =
        rules ?? new MinecraftVersionRuleEvaluator();

    public GameFilePlan Create()
    {
        var client = CreateClientJarPlan();
        var libraries = new LibraryFilePlanner(instance, _rules).Create();
        var assetIndex = AssetIndexReader.ReadIndexPlan(instance);
        var assets = AssetIndexReader.ReadObjects(instance, assetIndex);
        var extras = _CreateExtras();
        return new GameFilePlan(client, libraries, assetIndex, assets, extras);
    }

    public ClientJarPlan? CreateClientJarPlan()
    {
        var baseInstance = _ResolveBaseInstance();
        var download = instance.Json["downloads"]?["client"];
        var localPath = Path.Combine(baseInstance.Directory, $"{baseInstance.Name}.jar");
        if (download is null && !File.Exists(localPath)) return null;

        return new ClientJarPlan(
            localPath,
            download?["url"]?.ToString(),
            new FileExpectation(
                _Long(download?["size"]),
                download?["sha1"]?.ToString()));
    }

    private static IReadOnlyList<ExtraFilePlan> _CreateExtras()
    {
        var result = new List<ExtraFilePlan>();
        var authlibPath = Path.Combine(LaunchPaths.PureAsciiDirectory, "authlib-injector.jar");
        result.Add(
            new ExtraFilePlan(
                "authlib-injector",
                authlibPath,
                [],
                new FileExpectation()));

        var mesaPath = Path.Combine(
            LaunchPaths.PureAsciiDirectory,
            "mesa-loader-windows",
            JvmArgumentBuilder.MesaLoaderWindowsVersion,
            "Loader.jar");
        result.Add(
            new ExtraFilePlan(
                "mesa-loader",
                mesaPath,
                [],
                new FileExpectation()));

        var transformerPath = Path.Combine(LaunchPaths.PureAsciiDirectory, "transformer.jar");
        result.Add(
            new ExtraFilePlan(
                "transformer",
                transformerPath,
                [],
                new FileExpectation()));
        return result;
    }

    private MinecraftInstance _ResolveBaseInstance()
    {
        var current = instance;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!string.IsNullOrEmpty(current.InheritInstanceName)
               && visited.Add(current.InheritInstanceName))
            current = new MinecraftInstance(
                Path.Combine(current.GameDirectory, "versions", current.InheritInstanceName),
                current.GameDirectory);
        return current;
    }

    private static long _Long(JsonNode? node)
    {
        return node is not null && long.TryParse(node.ToString(), out var value)
            ? value
            : -1L;
    }
}