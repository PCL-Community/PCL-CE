using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using PCL.Core.IO;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Instance;

/// <summary>读取实例 JSON、合并 HMCL patches 与父实例，并检测继承循环。</summary>
public static class MinecraftInstanceLoader
{
    public static MinecraftVersionJson Load(
        string jsonPath,
        string gameDirectory,
        string instanceName)
    {
        return _Load(
            jsonPath,
            gameDirectory,
            instanceName,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    public static JsonObject? ReadJarVersionJson(string jarPath)
    {
        try
        {
            if (!File.Exists(jarPath))
                return null;

            using var archive = ZipFile.OpenRead(jarPath);
            var entry = archive.GetEntry("version.json");
            if (entry is null)
                return null;

            using var reader = new StreamReader(entry.Open());
            return JsonCompat.ParseNode(reader.ReadToEnd()) as JsonObject;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Instance", $"读取实例 Jar 中的 version.json 失败：{jarPath}");
            return null;
        }
    }

    public static string FindJsonPath(string directory, string name)
    {
        var expected = Path.Combine(directory, $"{name}.json");
        if (!Directory.Exists(directory) || File.Exists(expected))
            return expected;
        var files = Directory.GetFiles(directory, "*.json");
        return files.Length == 1 ? files[0] : expected;
    }

    private static MinecraftVersionJson _Load(
        string jsonPath,
        string gameDirectory,
        string instanceName,
        HashSet<string> stack)
    {
        if (!stack.Add(instanceName))
            throw new MinecraftInstanceException(
                $"实例继承出现循环：{string.Join(" -> ", stack)} -> {instanceName}");

        try
        {
            var ownJson = _ReadJson(jsonPath, out var jsonText);
            var isHmclFormat = ownJson.ContainsKey("patches") && !ownJson.ContainsKey("time");
            if (isHmclFormat) ownJson = _MergeHmclPatches(ownJson);

            var inheritName = ownJson["inheritsFrom"]?.ToString() ?? string.Empty;
            if (string.Equals(inheritName, instanceName, StringComparison.Ordinal))
                inheritName = string.Empty;

            if (string.IsNullOrEmpty(inheritName)
                && !isHmclFormat
                && jsonText.Contains("liteloader", StringComparison.OrdinalIgnoreCase)
                && !jsonText.Contains("logging", StringComparison.OrdinalIgnoreCase)
                && ownJson["jar"]?.ToString() is { Length: > 0 } jar
                && !string.Equals(jar, instanceName, StringComparison.Ordinal))
            {
                var parentPath = FindJsonPath(
                    Path.Combine(gameDirectory, "versions", jar),
                    jar);
                if (File.Exists(parentPath)) inheritName = jar;
            }

            JsonObject json;
            if (isHmclFormat || string.IsNullOrEmpty(inheritName))
            {
                inheritName = string.Empty;
                json = ownJson;
            }
            else
            {
                var parentDirectory = Path.Combine(gameDirectory, "versions", inheritName);
                var parentPath = FindJsonPath(parentDirectory, inheritName);
                if (!File.Exists(parentPath))
                    throw new MinecraftInstanceException($"找不到父实例 JSON：{parentPath}");
                var parent = _Load(parentPath, gameDirectory, inheritName, stack);
                json = _MergeVersion(parent.Json, ownJson);
            }

            json["id"] ??= instanceName;
            return new MinecraftVersionJson(json, jsonText, inheritName, isHmclFormat);
        }
        finally
        {
            stack.Remove(instanceName);
        }
    }

    private static JsonObject _ReadJson(string path, out string text)
    {
        text = string.Empty;
        if (!File.Exists(path))
            throw new MinecraftInstanceException($"找不到实例 JSON：{path}");
        text = Files.ReadAllTextOrEmpty(path);
        if (string.IsNullOrWhiteSpace(text))
            throw new MinecraftInstanceException($"实例 JSON 为空：{path}");
        try
        {
            return JsonCompat.ParseNode(text) as JsonObject
                ?? throw new MinecraftInstanceException($"实例 JSON 顶层不是对象：{path}");
        }
        catch (Exception ex) when (ex is not MinecraftInstanceException)
        {
            throw new MinecraftInstanceException($"实例 JSON 解析失败：{path}", ex);
        }
    }

    private static JsonObject _MergeVersion(JsonObject parent, JsonObject child)
    {
        var json = (JsonObject)Files.MergeJson(parent, child);
        foreach (
            var key in new[]
            {
                "game",
                "jvm"
            })
            if (parent["arguments"]?[key] is JsonArray inherited
                && child["arguments"]?[key] is JsonArray additions)
            {
                var combined = (JsonArray)inherited.DeepClone();
                foreach (var item in additions)
                    combined.Add(item?.DeepClone());
                json["arguments"]![key] = combined;
            }

        return json;
    }

    private static JsonObject _MergeHmclPatches(JsonObject json)
    {
        var patches = (json["patches"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .OrderBy(patch => MinecraftVersionHelper.Val((patch["priority"] ?? "0").ToString()))
            .ToList();

        JsonObject? merged = null;
        foreach (var patch in patches)
        {
            if (patch["id"] is null)
                continue;
            merged = merged is null
                ? (JsonObject)patch.DeepClone()
                : _MergeVersion(merged, patch);
        }

        if (merged is null)
            return json;
        if (json["id"] is { } id)
            merged["id"] = id.DeepClone();
        merged.Remove("inheritsFrom");
        return merged;
    }
}

/// <summary>合并继承后的实例版本 JSON。</summary>
public sealed record MinecraftVersionJson(
    JsonObject Json,
    string JsonText,
    string InheritInstanceName,
    bool IsHmclFormat);