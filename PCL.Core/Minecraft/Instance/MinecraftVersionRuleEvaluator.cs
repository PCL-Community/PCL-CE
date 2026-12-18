using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Instance;

/// <summary>Minecraft 版本 JSON 中 libraries、arguments 的规则判定。</summary>
public sealed class MinecraftVersionRuleEvaluator(IMinecraftPlatformRules? rules = null)
{
    private readonly IMinecraftPlatformRules? _rules =
        rules ?? ApplicationRuntime.GetService<IMinecraftPlatformRules>();

    public IReadOnlyList<string> NativeOsNames =>
        _rules?.NativeOsNames
        ??
        [
            .. new[]
            {
                "windows",
                "linux",
                "osx"
            }.Where(_ => false)
        ];

    public static Architecture CurrentArchitecture => RuntimeInformation.OSArchitecture;

    public IReadOnlyList<string> GetNativeClassifierNames(Architecture architecture)
    {
        return _rules?.GetNativeClassifierNames(architecture) ?? [];
    }

    public bool Check(JsonNode? ruleToken)
    {
        if (ruleToken is not JsonArray rules)
            return true;

        var allowed = false;
        foreach (var node in rules)
        {
            if (node is not JsonObject rule)
                continue;

            var matchesOs = _MatchesOs(rule["os"]);
            var matchesFeatures = _MatchesFeatures(rule["features"]);
            var matches = matchesOs && matchesFeatures;
            if (rule["action"]?.ToString() == "allow")
            {
                if (matches) allowed = true;
            }
            else if (matches)
            {
                allowed = false;
            }
        }

        return allowed;
    }

    private bool _MatchesOs(JsonNode? os)
    {
        if (os is null)
            return true;

        var result = true;
        if (os["name"] is { } nameNode)
        {
            var name = nameNode.ToString();
            result = name == "unknown"
                || (_rules?.MatchesOsRule(name, os["version"]?.ToString()) ?? true);
        }

        if (os["arch"] is { } archNode)
            result = result && (_rules?.MatchesArchRule(archNode.ToString()) ?? true);

        return result;
    }

    private static bool _MatchesFeatures(JsonNode? features)
    {
        return features switch
        {
            null => true,
            _ when features["is_demo_user"] is not null => false,
            JsonObject obj when obj.Any(p => p.Key.Contains("quick_play")) => false,
            _ => true
        };
    }

    public bool MatchesOsName(string osName)
    {
        return _rules?.MatchesOsRule(osName, null) ?? true;
    }

    public bool MatchesArch(string arch)
    {
        return _rules?.MatchesArchRule(arch) ?? true;
    }
}