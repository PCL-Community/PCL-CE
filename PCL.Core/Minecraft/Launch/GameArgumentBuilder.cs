using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using PCL.Core.App;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

public readonly record struct GameWindowSize(double Width, double Height);

/// <summary>构造 Minecraft Game 参数。</summary>
public sealed class GameArgumentBuilder(
    MinecraftInstance instance,
    LaunchCredential credential,
    LaunchRequest request,
    IReadOnlyList<LibraryPlan> libraries,
    ClientJarPlan? clientJar,
    JavaEntry java,
    NativesExtractor nativesExtractor,
    ILaunchSettings settings)
{
    private readonly MinecraftVersionRuleEvaluator _rules = new();

    public IReadOnlyList<string> Build()
    {
        var tokens = new List<string>();
        if (instance.IsOldJson)
        {
            var old = instance.Json["minecraftArguments"]!.ToString();
            if (!old.Contains("--height", StringComparison.Ordinal)
                && instance.ReleaseTime >= new DateTime(2013, 6, 17))
                old += " --height ${resolution_height} --width ${resolution_width}";
            tokens.AddRange(ArgumentTokenizer.Split(old));
        }

        if (instance.Json["arguments"]?["game"] is JsonArray)
            tokens.AddRange(_CollectInheritedGameArguments(instance));

        tokens = _FixOptiFineTweakClass(tokens);

        var replacements = BuildReplacements();
        var result = new ArgumentSubstitutor(replacements)
            .Replace(tokens)
            .ToList();

        _RemoveEmptyVersionType(result);
        _RemoveEmptyClientIdentity(result);
        result = result.Where(token => token.Length > 0).ToList();
        _ApplyExtraArguments(result);
        _AppendWorldAndServer(result);
        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    public Dictionary<string, string> BuildReplacements()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["${classpath_separator}"] = Path.PathSeparator.ToString(),
            ["${natives_directory}"] =
                ClassPathBuilder.Shorten(NativesExtractor.GetNativesDirectory(instance)),
            ["${library_directory}"] = ClassPathBuilder.Shorten(instance.LibrariesDirectory),
            ["${libraries_directory}"] = ClassPathBuilder.Shorten(instance.LibrariesDirectory),
            ["${launcher_name}"] = "PCLCE",
            ["${launcher_version}"] = Basics.VersionCode.ToString(CultureInfo.InvariantCulture),
            ["${version_name}"] = instance.Name,
            ["${version_type}"] = settings.TypeInfo,
            ["${game_directory}"] = ClassPathBuilder.Shorten(
                instance.WorkingDirectory.TrimEnd(Path.DirectorySeparatorChar)),
            ["${assets_root}"] = ClassPathBuilder.Shorten(instance.AssetsDirectory),
            ["${game_assets}"] = ClassPathBuilder.Shorten(
                Path.Combine(instance.AssetsDirectory, "virtual", "legacy")),
            ["${assets_index_name}"] = instance.AssetsIndexName,
            ["${user_properties}"] = "{}",
            ["${auth_player_name}"] = credential.Name,
            ["${auth_uuid}"] = credential.Uuid,
            ["${auth_access_token}"] = credential.AccessToken,
            ["${access_token}"] = credential.AccessToken,
            ["${auth_session}"] = credential.AccessToken,
            ["${user_type}"] = LaunchCredential.UserType,
            ["${clientid}"] = string.Empty,
            ["${auth_xuid}"] = string.Empty,
            ["${xuid}"] = string.Empty,
            ["${classpath}"] = new ClassPathBuilder(instance, libraries, clientJar, settings)
                .BuildString()
        };

        _ = request.Overrides.WindowScale <= 0 ? 1d : request.Overrides.WindowScale;
        var size = _GetGameWindowSize();
        _ApplyLegacyWindowSizeFix(ref size, java);
        result["${resolution_width}"] =
            Math.Round(size.Width).ToString(CultureInfo.InvariantCulture);
        result["${resolution_height}"] =
            Math.Round(size.Height).ToString(CultureInfo.InvariantCulture);
        return result;
    }

    private IEnumerable<string> _CollectInheritedGameArguments(MinecraftInstance current)
    {
        while (true)
        {
            if (current.Json["arguments"]?["game"] is JsonArray array)
                foreach (
                    var arg in array.SelectMany<JsonNode?, string>(node => node switch
                    {
                        JsonValue value when value.ToString() is { Length: > 0 } text
                            => [text],

                        JsonObject obj when _rules.Check(obj["rules"])
                            => obj["value"] switch
                            {
                                JsonArray values
                                    => values
                                        .Where(static item => item is not null)
                                        .Select(static item => item!.ToString()),
                                { } singleValue
                                    => [singleValue.ToString()],
                                _ => []
                            },

                        _ => []
                    }))
                    yield return arg;

            if (current.InheritInstanceName is not { Length: > 0 } inheritName)
                yield break;

            current = new MinecraftInstance(
                Path.Combine(current.GameDirectory, "versions", inheritName),
                current.GameDirectory);
        }
    }

    private static List<string> _FixOptiFineTweakClass(List<string> tokens)
    {
        var result = new List<string>(tokens);
        for (var i = 0; i < result.Count - 1; i++)
        {
            if (result[i] != "--tweakClass")
                continue;
            if (result[i + 1] == "optifine.OptiFineTweaker")
                result[i + 1] = "optifine.OptiFineForgeTweaker";
        }

        return result;
    }

    private static void _RemoveEmptyClientIdentity(List<string> tokens)
    {
        for (var i = tokens.Count - 2; i >= 0; i--)
            if (tokens[i] is "--clientId" or "--xuid" && tokens[i + 1].Length == 0)
            {
                tokens.RemoveAt(i + 1);
                tokens.RemoveAt(i);
            }
    }

    private static void _RemoveEmptyVersionType(List<string> tokens)
    {
        for (var i = tokens.Count - 2; i >= 0; i--)
            if (tokens[i] == "--versionType" && tokens[i + 1].Length == 0)
            {
                tokens.RemoveAt(i + 1);
                tokens.RemoveAt(i);
            }
    }

    private void _ApplyExtraArguments(List<string> tokens)
    {
        if (settings.GameWindowMode == GameWindowSizeMode.Fullscreen)
            tokens.Add("--fullscreen");

        tokens.AddRange(
            request
                .Overrides.ExtraGameArguments
                .SelectMany(ArgumentTokenizer.Split)
                .Where(token => token.Length > 0));

        tokens.AddRange(ArgumentTokenizer.Split(settings.GameArgs));

        if (request.Overrides.UseDemoMode == true)
            tokens.Add("--demo");
    }

    private void _AppendWorldAndServer(List<string> tokens)
    {
        var world = request.Overrides.WorldName;
        if (!string.IsNullOrEmpty(world))
        {
            tokens.Add("--quickPlaySingleplayer");
            tokens.Add(world);
            return;
        }

        var server = string.IsNullOrWhiteSpace(request.Overrides.ServerAddress)
            ? settings.ServerToEnter
            : request.Overrides.ServerAddress;
        if (string.IsNullOrWhiteSpace(server)) return;

        if (instance.ReleaseTime > new DateTime(2023, 4, 4))
        {
            tokens.Add("--quickPlayMultiplayer");
            tokens.Add(server);
            return;
        }

        var address = server;
        var port = "25565";
        var colon = server.LastIndexOf(':');
        if (colon > 0 && int.TryParse(server[(colon + 1)..], out _))
        {
            address = server[..colon];
            port = server[(colon + 1)..];
        }

        tokens.Add("--server");
        tokens.Add(address);
        tokens.Add("--port");
        tokens.Add(port);
    }

    private GameWindowSize _GetGameWindowSize()
    {
        return settings.GameWindowMode switch
        {
            GameWindowSizeMode.Launcher
                => new GameWindowSize(
                    request.Overrides.LauncherWindowWidth ?? 854d,
                    (request.Overrides.LauncherWindowHeight ?? 480d) - 29.5d),
            GameWindowSizeMode.Custom
                => new GameWindowSize(
                    Math.Max(100d, settings.GameWindowWidth),
                    Math.Max(100d, settings.GameWindowHeight)),
            _ => new GameWindowSize(854d, 480d)
        };
    }

    private void _ApplyLegacyWindowSizeFix(ref GameWindowSize size, JavaEntry javaEntry)
    {
        var scale = request.Overrides.WindowScale;
        if (instance.Info.Drop > 120
            || javaEntry.Installation is not
            {
                MajorVersion: <= 8,
                Version.Revision: >= 200 and <= 321
            }
            || instance.Info.HasOptiFine
            || instance.Info.HasForge
            || scale == 0d
            || scale == 1d)
            return;

        size = new GameWindowSize(size.Width / scale, size.Height / scale);
    }
}

/// <summary>构造 Minecraft ClassPath 顺序。</summary>
public sealed class ClassPathBuilder(
    MinecraftInstance instance,
    IReadOnlyList<LibraryPlan> libraries,
    ClientJarPlan? clientJar,
    ILaunchSettings settings)
{
    public IReadOnlyList<string> Build()
    {
        List<string> result =
        [
            .. settings.ClasspathHead
                .Split(
                    Path.PathSeparator,
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        ];

        LibraryPlan? optiFine = null;
        foreach (var library in libraries.Where(library => !library.IsNative))
        {
            if (instance.Info.HasCleanroom
                && (library.MavenId.Contains("org.lwjgl.lwjgl:lwjgl:2.9.4")
                    || library.MavenId.Contains("net.java.dev.jna:platform:3.4.0")
                    || library.MavenId.Contains("com.ibm.icu:icu4j-core-mojang:51.2")))
                continue;

            if (library.Name.Contains("optifine:OptiFine"))
                optiFine = library;
            else
                result.Add(library.LocalPath);
        }

        if (clientJar is not null)
            result.Add(clientJar.LocalPath);
        if (optiFine is not null)
            result.Insert(Math.Max(0, result.Count - 2), optiFine.LocalPath);

        return result;
    }

    public string BuildString()
    {
        return string.Join(Path.PathSeparator, Build());
    }

    public static string Shorten(string path)
    {
        var service = ApplicationRuntime.GetService<IPlatformPathService>();
        return service?.ShortenPath(path) ?? path;
    }
}