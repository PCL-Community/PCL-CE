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
    private readonly MinecraftVersionRuleEvaluator _rules =
        rules ?? new MinecraftVersionRuleEvaluator();

    public GameFilePlan Create(bool skipProvisioning = false)
    {
        var client = CreateClientJarPlan();
        var libraries = new LibraryFilePlanner(instance, _rules).Create();
        return skipProvisioning
            ? new GameFilePlan(
                client,
                libraries,
                null,
                [],
                [])
            : new GameFilePlan(
                client,
                libraries,
                AssetIndexReader.ReadIndexPlan(instance),
                [],
                _CreateExtras());
    }

    public ClientJarPlan? CreateClientJarPlan()
    {
        var baseInstance = _ResolveBaseInstance();
        var download = baseInstance.Json["downloads"]?["client"];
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
        if (!instance.IsHmclFormat
            && instance.Json["jar"]?.ToString() is { Length: > 0 } jar and not ("." or "..")
            && Path.GetFileName(jar) == jar)
        {
            var target = new MinecraftInstance(
                Path.Combine(instance.GameDirectory, "versions", jar),
                instance.GameDirectory);
            if (File.Exists(target.JsonPath)) return target;
        }

        if (instance.Info.Drop >= 170
            && (instance.Info.HasForge || instance.Info.HasNeoForge)
            && File.Exists(instance.JarPath))
            return instance;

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