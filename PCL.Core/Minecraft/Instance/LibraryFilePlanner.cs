using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using PCL.Core.App;
using PCL.Core.IO.Download;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Instance;

public sealed record LibraryPlan(
    string MavenId,
    string Name,
    string LocalPath,
    IReadOnlyList<string> Urls,
    FileExpectation Expectation,
    bool IsNative,
    bool IsLocal)
{
    public string Version
    {
        get
        {
            var parts = MavenId.Split(':');
            return parts.Length >= 3 ? parts[2] : string.Empty;
        }
    }

    public override string ToString()
    {
        return $"{(IsNative ? "[Native] " : "")}{MavenId} -> {LocalPath}";
    }
}

/// <summary>根据版本 JSON 生成支持库文件计划。</summary>
public sealed class LibraryFilePlanner(
    JsonObject json,
    string librariesRoot,
    string localRoot,
    MinecraftVersionRuleEvaluator? ruleEvaluator = null)
{
    private readonly MinecraftVersionRuleEvaluator _rules =
        ruleEvaluator ?? new MinecraftVersionRuleEvaluator();

    public LibraryFilePlanner(
        MinecraftInstance instance,
        MinecraftVersionRuleEvaluator? ruleEvaluator = null)
        : this(
            instance.Json,
            instance.LibrariesDirectory,
            instance.Directory,
            ruleEvaluator)
    {
    }

    public IReadOnlyList<LibraryPlan> Create()
    {
        var result = new List<LibraryPlan>();
        if (json["libraries"] is not JsonArray libraries)
            return result;

        foreach (var node in libraries)
        {
            if (node is not JsonObject library) continue;
            if (!_rules.Check(library["rules"])) continue;

            var mavenId = library["name"]?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(mavenId)) continue;

            var rootUrl = library["url"]?.ToString();
            if (!string.IsNullOrEmpty(rootUrl))
                rootUrl = rootUrl.TrimEnd('/')
                    + "/"
                    + MavenPathResolver
                        .GetRelativePath(mavenId)
                        .Replace(Path.DirectorySeparatorChar, '/');

            var isLocal = string.Equals(
                library["hint"]?.ToString(),
                "local",
                StringComparison.OrdinalIgnoreCase);
            var isNative = library["natives"] is not null
                || _GetClassifier(mavenId)
                    ?.StartsWith(
                        "natives",
                        StringComparison.OrdinalIgnoreCase)
                == true;
            var plan = isNative
                ? _CreateNativePlan(library, mavenId, rootUrl, isLocal)
                : _CreateArtifactPlan(library, mavenId, rootUrl, isLocal);

            if (plan is not null) result.Add(plan);
        }

        _ApplyNativeOverrides(result);
        return _Deduplicate(result);
    }

    private LibraryPlan? _CreateArtifactPlan(
        JsonObject library,
        string mavenId,
        string? rootUrl,
        bool isLocal)
    {
        var artifact = library["downloads"]?["artifact"];
        var artifactPath = artifact?["path"]?.ToString();
        var localPath = isLocal && artifactPath is null
            ? MavenPathResolver.GetArtifactPath(
                Path.Combine(localRoot, "libraries"),
                _LocalMavenPath(mavenId))
            : artifactPath is null
                ? MavenPathResolver.GetLibraryPath(librariesRoot, mavenId)
                : _SafeArtifactPath(artifactPath);

        if (localPath is null) return null;
        localPath = _ApplyOptiFineInstaller(mavenId, localPath);

        var urls = new List<string>();
        if (rootUrl is not null) urls.Add(rootUrl);
        if (artifact?["url"]?.ToString() is { Length: > 0 } artifactUrl) urls.Add(artifactUrl);

        if (!isLocal
            && urls.Count == 0
            && mavenId.StartsWith("optifine:OptiFine:", StringComparison.Ordinal))
        {
            var version = mavenId.Split(':')[2];
            var prefix = version.Contains("_pre") ? "preview_" : "";
            var file = Path.GetFileName(localPath).Replace("-", "_");
            urls.Add(
                $"https://bmclapi2.bangbang93.com/maven/com/optifine/{prefix}{version.Split('_')[0]}/{file}");
        }

        return new LibraryPlan(
            mavenId,
            _NameWithoutVersion(mavenId),
            localPath,
            [.. urls.Distinct()],
            new FileExpectation(
                _Long(artifact?["size"]),
                artifact?["sha1"]?.ToString()),
            false,
            isLocal);
    }

    private LibraryPlan? _CreateNativePlan(
        JsonObject library,
        string mavenId,
        string? rootUrl,
        bool isLocal)
    {
        var nativeName = _GetNativeName(library) ?? _GetClassifier(mavenId);
        if (nativeName is null) return null;

        var classifier = _GetNativeClassifier(library)
            ?? library["downloads"]?["artifact"];
        var classifierPath = classifier?["path"]?.ToString();
        var localPath = _SafeArtifactPath(
            classifierPath
            ?? MavenPathResolver
                .GetRelativePath(mavenId)
                .Replace(".jar", $"-{nativeName}.jar")
                .Replace("${arch}", Environment.Is64BitOperatingSystem ? "64" : "32"));
        if (localPath is null) return null;

        var urls = new List<string>();
        if (rootUrl is not null) urls.Add(rootUrl);
        if (classifier?["url"]?.ToString() is { Length: > 0 } classifierUrl)
            urls.Add(classifierUrl);

        return new LibraryPlan(
            mavenId,
            _NameWithoutVersion(mavenId),
            localPath,
            [.. urls.Distinct()],
            new FileExpectation(
                _Long(classifier?["size"] ?? library["downloads"]?["artifact"]?["size"]),
                classifier?["sha1"]?.ToString()
                ?? library["downloads"]?["artifact"]?["sha1"]?.ToString()),
            true,
            isLocal);
    }

    private string? _GetNativeName(JsonObject library)
    {
        if (library["natives"] is not JsonObject natives) return null;
        foreach (var osName in _rules.NativeOsNames)
            if (natives[osName] is { } node)
                return node.ToString();
        return null;
    }

    private JsonNode? _GetNativeClassifier(JsonObject library)
    {
        if (library["downloads"]?["classifiers"] is not JsonObject classifiers) return null;
        foreach (
            var classifier in _rules.GetNativeClassifierNames(
                MinecraftVersionRuleEvaluator.CurrentArchitecture))
            if (classifiers[classifier] is { } node)
                return node;
        return null;
    }

    private string? _SafeArtifactPath(string artifactPath)
    {
        try
        {
            return MavenPathResolver.GetArtifactPath(librariesRoot, artifactPath);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string _LocalMavenPath(string mavenId)
    {
        var parts = mavenId.Split(':');
        return parts.Length < 3
            ? mavenId
            : Path.Combine(
                parts[0].Replace('.', '/'),
                parts[1],
                parts[2],
                $"{parts[1]}-{parts[2]}.jar");
    }

    private static string _NameWithoutVersion(string mavenId)
    {
        var parts = mavenId.Split(':');
        return parts.Length >= 3 ? $"{parts[0]}:{parts[1]}" : mavenId;
    }

    private static string _ApplyOptiFineInstaller(string mavenId, string localPath)
    {
        var parts = mavenId.Split(':');
        if (parts.Length < 3
            || !parts[0].Equals("optifine", StringComparison.OrdinalIgnoreCase)
            || !parts[1].Equals("OptiFine", StringComparison.OrdinalIgnoreCase))
            return localPath;

        var versionParts = parts[2].Split('.');
        if (versionParts.Length <= 1) return localPath;

        var major = (int)Math.Round(
            MinecraftVersionHelper.Val(
                versionParts[1].Split('_')[0]));
        var minor = (int)Math.Round(
            MinecraftVersionHelper.Val(
                versionParts.Length > 2 ? versionParts[2].Split('_')[0] : "0"));
        var installerPath = localPath.Replace(".jar", "-installer.jar");
        if ((major != 12 && (major != 20 || minor < 4) && major < 21)
            || !File.Exists(installerPath))
            return localPath;

        LogWrapper.Info("Library", $"已将 {mavenId} 替换为对应的 Installer 文件");
        return installerPath;
    }

    private static string? _GetClassifier(string mavenId)
    {
        var parts = mavenId.Split(':');
        return parts.Length >= 4 ? parts[3] : null;
    }

    private static long _Long(JsonNode? node)
    {
        if (node is null) return -1L;
        return long.TryParse(node.ToString(), out var value) ? value : -1L;
    }

    private static List<LibraryPlan> _Deduplicate(List<LibraryPlan> plans)
    {
        var result = new Dictionary<string, LibraryPlan>(StringComparer.Ordinal);
        foreach (var plan in plans)
        {
            var key = $"{plan.Name}|{_GetClassifier(plan.MavenId)}|{plan.IsNative}";
            if (!result.TryGetValue(key, out var existing)
                || MinecraftVersionComparer.CompareVersionGe(plan.Version, existing.Version))
                result[key] = plan;
        }

        return [.. result.Values];
    }

    private void _ApplyNativeOverrides(List<LibraryPlan> plans)
    {
        try
        {
            using var stream = Basics.GetResourceStream("Resources/lwjgl-native-overrides.json");
            if (stream is null) return;
            var root = JsonCompat.ParseNode(new StreamReader(stream).ReadToEnd());
            if (root["replacements"] is not JsonObject replacements) return;

            for (var i = 0; i < plans.Count; i++)
            {
                var plan = plans[i];
                if (plan.IsLocal
                    || !replacements.TryGetPropertyValue(plan.MavenId, out var entry)
                    || entry is not JsonObject obj)
                    continue;

                var replacementName = obj["name"]?.ToString();
                if (string.IsNullOrEmpty(replacementName))
                    continue;
                var parts = replacementName.Split(':');
                if (parts.Length < 4 && plan.IsNative)
                {
                    var file = Path.GetFileNameWithoutExtension(plan.LocalPath);
                    var start = file.IndexOf("-natives-", StringComparison.Ordinal);
                    if (start < 0
                        || replacements[$"{plan.MavenId}:{file[(start + 1)..]}"] is not JsonObject
                            native)
                        continue;
                    obj = native;
                    replacementName = obj["name"]?.ToString();
                    if (string.IsNullOrEmpty(replacementName))
                        continue;
                }

                var localPath = MavenPathResolver.GetLibraryPath(librariesRoot, replacementName);
                plans[i] = plan with
                {
                    MavenId = replacementName,
                    LocalPath = localPath,
                    Urls =
                    [
                        "https://libraries.minecraft.net/"
                        + MavenPathResolver
                            .GetRelativePath(replacementName)
                            .Replace(Path.DirectorySeparatorChar, '/')
                    ],
                    Expectation = new FileExpectation(
                        long.TryParse(obj["size"]?.ToString(), out var size) ? size : -1L,
                        obj["sha1"]?.ToString())
                };
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Library", "读取原生库覆盖表失败");
        }
    }
}