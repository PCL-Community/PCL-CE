using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Instance;

/// <summary>实例 JSON 的加载结果和展示无关的领域元数据。</summary>
public sealed record MinecraftInstanceMetadata(
    DateTime ReleaseTime,
    MinecraftInstanceInfo Info,
    MinecraftInstanceState State,
    string WorkingDirectory);

/// <summary>从合并后的版本 JSON 识别加载器、原版版本和实例状态。</summary>
public static class MinecraftLoaderDetector
{
    private static readonly string[] _SnapshotNames =
    [
        "w",
        "snapshot",
        "rc",
        "pre",
        "experimental",
        "-"
    ];

    public static MinecraftInstanceMetadata Detect(
        MinecraftVersionJson version,
        string name,
        string directory,
        string gameDirectory,
        JsonObject? jarVersionJson,
        InstanceIsolationSettings isolationSettings)
    {
        var json = version.Json;
        var releaseTime = JsonCompat.TryGetDateTime(json["releaseTime"], out var release)
            ? release
            : new DateTime(1970, 1, 1, 15, 0, 0);

        var vanillaName = _Resolve(
            json,
            name,
            version.InheritInstanceName,
            jarVersionJson,
            releaseTime,
            out var reliable);

        var info = new MinecraftInstanceInfo
        {
            VanillaName = _Normalize(vanillaName),
            Reliable = reliable
        };
        info.Vanilla = MinecraftVersionHelper.ParseThreePartVersion(info.VanillaName);

        var raw = json.ToJsonString();
        var lower = raw.ToLowerInvariant();
        if (lower.Contains("\"type\":\"fool\"") || lower.Contains("\"type\": \"fool\""))
            info.VanillaName = string.IsNullOrEmpty(info.VanillaName) ? "fool" : info.VanillaName;

        if (lower.Contains("optifine"))
        {
            info.HasOptiFine = true;
            info.OptiFine = MinecraftVersionHelper.Seek(raw, RegexPatterns.OptiFineVersion);
        }

        if (lower.Contains("liteloader"))
            info.HasLiteLoader = true;

        if (lower.Contains("labymod_data"))
        {
            info.HasLabyMod = true;
            var data = json["labymod_data"];
            info.LabyMod = data?["version"]?.ToString()
                ?? MinecraftVersionHelper.Seek(raw, RegexPatterns.LabyModVersion);
            if (data?["channelType"]?.ToString() is { Length: > 0 } channel)
                info.LabyMod =
                    $"{info.LabyMod} {char.ToUpperInvariant(channel[0])}{channel[1..]}".Trim();
        }
        else if (lower.Contains("net.legacyfabric:intermediary"))
        {
            info.HasLegacyFabric = true;
            info.LegacyFabric = MinecraftVersionHelper
                .Seek(raw, RegexPatterns.LegacyFabricVersion)
                ?.Replace("+build", "");
        }
        else if (lower.Contains("net.fabricmc:fabric-loader"))
        {
            info.HasFabric = true;
            info.Fabric = MinecraftVersionHelper
                .Seek(raw, RegexPatterns.FabricVersion)
                ?.Replace("+build", "");
        }
        else if (lower.Contains("org.quiltmc:quilt-loader"))
        {
            info.HasQuilt = true;
            info.Quilt = MinecraftVersionHelper
                .Seek(raw, RegexPatterns.QuiltVersion)
                ?.Replace("+build", "");
        }
        else if (lower.Contains("com.cleanroommc:cleanroom:"))
        {
            info.HasCleanroom = true;
            info.Cleanroom = MinecraftVersionHelper
                .Seek(raw, RegexPatterns.CleanroomVersion)
                ?.Replace("+build", "");
        }
        else if (lower.Contains("minecraftforge") && !lower.Contains("net.neoforge"))
        {
            info.HasForge = true;
            info.Forge = MinecraftVersionHelper.Seek(raw, RegexPatterns.ForgeMainVersion)
                ?? MinecraftVersionHelper.Seek(raw, RegexPatterns.ForgeLibVersion);
        }
        else if (lower.Contains("net.neoforge"))
        {
            info.HasNeoForge = true;
            info.NeoForge = MinecraftVersionHelper.Seek(raw, RegexPatterns.NeoForgeVersion);
        }

        var isSnapshot = _IsSnapshot(info, name, json);
        var state = info.VanillaName switch
        {
            MinecraftInstanceInfo.UnknownVanillaName => MinecraftInstanceState.Error,
            "Old" => MinecraftInstanceState.Old,
            _ when isSnapshot => MinecraftInstanceState.Snapshot,
            _ => MinecraftInstanceState.Original
        };

        state = (json["type"]?.ToString() == "fool", info) switch
        {
            (true, _) => MinecraftInstanceState.Fool,
            (_, { HasLabyMod: true }) => MinecraftInstanceState.LabyMod,
            (_, { HasLegacyFabric: true }) => MinecraftInstanceState.LegacyFabric,
            (_, { HasFabric: true }) => MinecraftInstanceState.Fabric,
            (_, { HasQuilt: true }) => MinecraftInstanceState.Quilt,
            (_, { HasCleanroom: true }) => MinecraftInstanceState.Cleanroom,
            (_, { HasForge: true }) => MinecraftInstanceState.Forge,
            (_, { HasNeoForge: true }) => MinecraftInstanceState.NeoForge,
            (_, { HasLiteLoader: true }) => MinecraftInstanceState.LiteLoader,
            (_, { HasOptiFine: true }) => MinecraftInstanceState.OptiFine,
            _ => state
        };

        var isRelease = state != MinecraftInstanceState.Fool
            && !isSnapshot
            && info.VanillaName is not ("Old" or "pending" or "Unknown");
        var workingDirectory = MinecraftInstancePaths.ResolveWorkingDirectory(
            directory,
            gameDirectory,
            info.Moddable,
            isRelease,
            isolationSettings);

        return new MinecraftInstanceMetadata(releaseTime, info, state, workingDirectory);
    }

    private static bool _IsSnapshot(MinecraftInstanceInfo info, string name, JsonObject json)
    {
        var vanilla = info.VanillaName;
        if (_SnapshotNames.Any(value => vanilla.Contains(value, StringComparison.OrdinalIgnoreCase))
            || name.Contains("combat", StringComparison.OrdinalIgnoreCase))
            return true;
        var type = json["type"]?.ToString();
        return type is "snapshot" or "pending";
    }

    private static string _Resolve(
        JsonObject json,
        string name,
        string inheritInstanceName,
        JsonObject? jarVersionJson,
        DateTime releaseTime,
        out bool reliable)
    {
        reliable = true;
        try
        {
            var directMatch = (
                    releaseTime.Year,
                    json["type"]?.ToString(),
                    json["clientVersion"],
                    inheritInstanceName) switch
                {
                    (> 2000 and < 2013, _, _, _) => "Old",
                    (_, "pending", _, _) => "pending",
                    (_, _, { } clientVer, _) => clientVer.ToString(),
                    _ => TryResolveFromPatchesAndArgs(json)
                };

            if (directMatch is not null)
                return directMatch;

            if (!string.IsNullOrEmpty(inheritInstanceName))
                return json["jar"]?.ToString() is { Length: > 0 } jar
                    ? jar
                    : inheritInstanceName;

            var resolved = TrySeekDownloads(json)
                ?? TrySeekLibraries(json)
                ?? json["jar"]?.ToString()
                ?? (jarVersionJson?["name"]?.ToString() is { Length: > 0 and < 32 } jarVer
                    ? jarVer
                    : null)
                ?? NullIfEmpty(
                    MinecraftVersionHelper.Seek(
                        json["id"]?.ToString(),
                        RegexPatterns.MinecraftJsonVersion));

            if (resolved is not null)
                return resolved;

            if (NullIfEmpty(
                    MinecraftVersionHelper.Seek(
                        name,
                        RegexPatterns.MinecraftJsonVersion))
                is { } folderVersion)
            {
                reliable = false;
                return folderVersion;
            }

            var rawVersion = TrySeekRawJson(json);
            reliable = rawVersion is not null;
            return rawVersion ?? MinecraftInstanceInfo.UnknownVanillaName;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Instance", $"识别实例版本失败：{name}");
            reliable = false;
            return MinecraftInstanceInfo.UnknownVanillaName;
        }

        static string? NullIfEmpty(string? value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        static string? TryResolveFromPatchesAndArgs(JsonObject json)
        {
            if (json["patches"] is JsonArray patches)
            {
                var gamePatch = patches
                    .OfType<JsonObject>()
                    .FirstOrDefault(p => p["id"]?.ToString() == "game" && p["version"] is not null);
                if (gamePatch is not null)
                    return gamePatch["version"]!.ToString();
            }

            if (json["arguments"]?["game"] is JsonArray gameArgs)
                for (var i = 0; i < gameArgs.Count - 1; i++)
                    if (gameArgs[i]?.ToString() == "--fml.mcVersion")
                        return gameArgs[i + 1]?.ToString()
                            ?? MinecraftInstanceInfo.UnknownVanillaName;

            if (json["arguments"]?["jvm"] is JsonArray jvmArgs)
                foreach (var arg in jvmArgs)
                    if (NullIfEmpty(
                            MinecraftVersionHelper.Seek(
                                arg?.ToString(),
                                RegexPatterns.LabyModVersion)) is { } labyVer)
                        return labyVer;

            return null;
        }

        static string? TrySeekDownloads(JsonObject json)
        {
            return NullIfEmpty(
                MinecraftVersionHelper.Seek(
                    json["downloads"]?.ToJsonString(),
                    RegexPatterns.MinecraftDownloadUrlVersion));
        }

        static string? TrySeekLibraries(JsonObject json)
        {
            if (json["libraries"]?.ToJsonString() is not { Length: > 0 } libraries)
                return null;

            ReadOnlySpan<Regex> patterns =
            [
                RegexPatterns.ForgeLibVersion,
                RegexPatterns.OptiFineLibVersion,
                RegexPatterns.FabricLikeLibVersion
            ];

            foreach (var regex in patterns)
                if (NullIfEmpty(MinecraftVersionHelper.Seek(libraries, regex)) is { } found)
                    return found;

            return null;
        }

        static string? TrySeekRawJson(JsonObject json)
        {
            var raw = (JsonObject)json.DeepClone();
            raw.Remove("libraries");
            return NullIfEmpty(
                MinecraftVersionHelper.Seek(
                    raw.ToJsonString(),
                    RegexPatterns.MinecraftJsonVersion));
        }
    }

    private static string _Normalize(string? vanillaName)
    {
        if (string.IsNullOrWhiteSpace(vanillaName))
            return MinecraftInstanceInfo.UnknownVanillaName;

        var result = vanillaName;
        if (result.StartsWith("20.", StringComparison.Ordinal)
            || result.StartsWith("21.", StringComparison.Ordinal))
            result = $"1.{result}";
        return result
            .Replace("_unobfuscated", string.Empty)
            .Replace(" Unobfuscated", string.Empty);
    }
}