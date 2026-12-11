using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

/// <summary>构造 Minecraft JVM 参数。</summary>
public sealed class JvmArgumentBuilder(
    MinecraftInstance instance,
    LaunchCredential credential,
    IReadOnlyList<LibraryPlan> libraries,
    JavaEntry java,
    NativesExtractor nativesExtractor,
    LaunchResourceProvisioner resources,
    ILaunchSettings settings)
{
    public const string MesaLoaderWindowsVersion = "26.0.4";

    private readonly MinecraftVersionRuleEvaluator _rules = new();

    public IReadOnlyList<string> Build()
    {
        var result = instance.Json["arguments"]?["jvm"] is not null
            ? _BuildNew()
            : _BuildOld();
        return _Deduplicate(result);
    }

    private List<string> _BuildOld()
    {
        var result = new List<string>
        {
            "-XX:HeapDumpPath=MojangTricksIntelDriversForPerformance_javaw.exe_minecraft.exe.heapdump"
        };

        var custom = settings.JvmArgs;
        if (!custom.Contains(
                "-Dlog4j2.formatMsgNoLookups=true",
                StringComparison.OrdinalIgnoreCase))
            custom += " -Dlog4j2.formatMsgNoLookups=true";
        custom = custom.Replace(" -XX:MaxDirectMemorySize=256M", string.Empty);
        result.InsertRange(0, ArgumentTokenizer.Split(custom));

        _ApplyMemoryArgs(result);
        _ApplyPreferredIpStackArgs(result);
        result.Add(
            $"-Djava.library.path={ClassPathBuilder.Shorten(NativesExtractor.GetNativesDirectory(instance))}");
        result.Add("-cp");
        result.Add("${classpath}");
        _AddAuthlibInjector(result);
        _AddDebugLog4j(result);
        _AddRenderer(result);
        _AddProxy(result);
        _AddLegacyFix(result);
        _AddJavaWrapper(result);

        var mainClass = instance.Json["mainClass"]?.ToString()
            ?? throw new InvalidOperationException("实例 JSON 缺少 mainClass");
        result.Add(mainClass);
        return result;
    }

    private List<string> _BuildNew()
    {
        var result = new List<string>();
        _CollectInheritedJvmArguments(result);
        _ApplySecretJvmArgs(result);
        _AddAuthlibInjector(result);
        _AddLwjglUnsafeAgent(result);
        _AddDebugLog4j(result);
        _AddRenderer(result);
        _AddProxy(result);
        _AddJavaWrapper(result);

        var mainClass = instance.Json["mainClass"]?.ToString()
            ?? throw new InvalidOperationException("实例 JSON 缺少 mainClass");
        result.Add(mainClass);
        return result;
    }

    private void _CollectInheritedJvmArguments(List<string> result)
    {
        var current = instance;
        while (true)
        {
            if (current.Json["arguments"]?["jvm"] is JsonArray array)
                result.AddRange(
                    array.SelectMany<JsonNode?, string>(node => node switch
                    {
                        JsonValue value when
                            value.ToString() is { Length: > 0 } text
                            => [text],

                        JsonObject obj when
                            _rules.Check(obj["rules"]) => obj["value"] switch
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
                    }));

            if (current.InheritInstanceName is not { Length: > 0 } inheritName)
                break;

            current = new MinecraftInstance(
                Path.Combine(current.GameDirectory, "versions", inheritName),
                current.GameDirectory);
        }
    }

    private void _ApplySecretJvmArgs(List<string> result)
    {
        result.InsertRange(0, ArgumentTokenizer.Split(settings.JvmArgs));
        _ApplyPreferredIpStackArgs(result);
        _ApplyMemoryArgs(result);
        if (!result.Any(token =>
                token.Contains(
                    "-Dlog4j2.formatMsgNoLookups=true",
                    StringComparison.Ordinal)))
            result.Add("-Dlog4j2.formatMsgNoLookups=true");

        _ApplyEncodingArgs(result);
    }

    private void _ApplyPreferredIpStackArgs(List<string> result)
    {
        switch (settings.PreferredIpStack)
        {
            case JvmPreferredIpStack.PreferV4:
                result.Add("-Djava.net.preferIPv4Stack=true");
                result.Add("-Djava.net.preferIPv4Addresses=true");
                break;
            case JvmPreferredIpStack.PreferV6:
                result.Add("-Djava.net.preferIPv6Stack=true");
                result.Add("-Djava.net.preferIPv6Addresses=true");
                break;
        }
    }

    private void _ApplyMemoryArgs(List<string> result)
    {
        var totalMb = MemoryAllocator.GetRam(
                instance,
                !java.Installation.Is64Bit,
                settings)
            * 1024d;
        var max = Math.Floor(totalMb).ToString(CultureInfo.InvariantCulture);
        result.Add($"-Xmn{Math.Floor(totalMb * 0.15d).ToString(CultureInfo.InvariantCulture)}m");
        result.Add($"-Xmx{max}m");

        if (result.Any(token => token.Contains("-Xms", StringComparison.OrdinalIgnoreCase)))
            return;

        if (settings.LockMemory)
        {
            result.Add($"-Xms{max}m");
            return;
        }

        var initial = MemoryAllocator.GetInitialRam(instance, !java.Installation.Is64Bit, settings);
        if (initial.HasValue)
            result.Add(
                $"-Xms{Math.Floor(initial.Value * 1024d).ToString(CultureInfo.InvariantCulture)}m");
    }

    private void _ApplyEncodingArgs(List<string> result)
    {
        if (java.Installation.MajorVersion > 8)
        {
            if (!result.Any(token => token.Contains("-Dstdout.encoding=")))
                result.Insert(0, "-Dstdout.encoding=UTF-8");
            if (!result.Any(token => token.Contains("-Dstderr.encoding=")))
                result.Insert(0, "-Dstderr.encoding=UTF-8");
        }

        if (java.Installation.MajorVersion >= 18
            && !result.Any(token => token.Contains("-Dfile.encoding=")))
            result.Insert(0, "-Dfile.encoding=COMPAT");
    }

    private void _AddAuthlibInjector(List<string> result)
    {
        if (!string.Equals(credential.Type, "Auth", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(credential.Server))
            return;

        if (ApplicationRuntime.Current.Platform.Java.SupportsJavaw
            && java.Installation.MajorVersion >= 6)
            result.Add("-Djavax.net.ssl.trustStoreType=WINDOWS-ROOT");

        var server = credential.Server.Replace("/authserver", string.Empty);
        var path = Path.Combine(LaunchPaths.PureAsciiDirectory, "authlib-injector.jar");
        if (!File.Exists(path))
        {
            LogWrapper.Warn("Launch", $"authlib-injector.jar 不存在，跳过注入：{path}");
            return;
        }

        result.Insert(0, "-Dauthlibinjector.side=client");
        result.Insert(0, $"-javaagent:{path}={server}");
    }

    private void _AddDebugLog4j(List<string> result)
    {
        if (!settings.UseDebugLog4j2Config) return;
        var legacy = instance.ReleaseTime.Year < 2017;
        var path = resources.TryExtract(
            legacy
                ? "Resources/log4j2-legacy-debug.xml"
                : "Resources/log4j2-debug.xml",
            legacy
                ? "log4j2-legacy-debug.xml"
                : "log4j2-debug.xml");
        if (path is not null)
            result.Insert(0, $"-Dlog4j.configurationFile={path}");
    }

    private void _AddRenderer(List<string> result)
    {
        if (!ApplicationRuntime.Current.Platform.Java.SupportsJavaw)
            return;

        var renderer = settings.InstanceRenderer != 0
            ? settings.InstanceRenderer - 1
            : settings.Renderer;
        if (renderer == 0)
            return;

        var path = Path.Combine(
            LaunchPaths.PureAsciiDirectory,
            "mesa-loader-windows",
            MesaLoaderWindowsVersion,
            "Loader.jar");
        var name = renderer switch
        {
            1 => "llvmpipe",
            2 => "d3d12",
            _ => "zink"
        };
        result.Insert(0, $"-javaagent:{path}={name}");
    }

    private void _AddProxy(List<string> result)
    {
        if (!settings.UseProxy || string.IsNullOrWhiteSpace(settings.ProxyAddress))
            return;

        try
        {
            var proxy = new Uri(settings.ProxyAddress);
            var port = proxy.Port == -1
                ? proxy.Scheme == "https" ? 443 : 80
                : proxy.Port;
            result.Add($"-Dhttp.proxyHost={proxy.Host}");
            result.Add($"-Dhttps.proxyHost={proxy.Host}");
            result.Add($"-Dhttp.proxyPort={port}");
            result.Add($"-Dhttps.proxyPort={port}");
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", "解析实例代理配置失败");
        }
    }

    private void _AddLegacyFix(List<string> result)
    {
        if (settings.DisableLF)
            return;
        if (instance.ReleaseTime >= new DateTime(2013, 6, 25)
            || instance.ReleaseTime.Year <= 2000)
            return;

        var path = resources.TryExtract("Resources/legacyfix.jar", "legacyfix.jar");
        if (path is null)
            return;

        result.Add($"-javaagent:{path}");
        if (instance.ReleaseTime < new DateTime(2011, 5, 25))
            result.Add("-Djava.util.Arrays.useLegacyMergeSort=true");
    }

    private void _AddJavaWrapper(List<string> result)
    {
        if (!ApplicationRuntime.Current.Platform.Java.SupportsJavaLaunchWrapper
            || settings.DisableJlw
            || Encoding.Default.CodePage != 65001)
            return;

        var path = resources.TryExtract("Resources/java-wrapper.jar", "JavaWrapper.jar");
        if (path is null)
            return;

        if (java.Installation.MajorVersion >= 9)
            result.Add(
                "--add-exports cpw.mods.bootstraplauncher/cpw.mods.bootstraplauncher=ALL-UNNAMED");
        result.Add(
            $"-Doolloo.jlw.tmpdir={LaunchPaths.PureAsciiDirectory.TrimEnd(Path.DirectorySeparatorChar)}");
        result.Add("-jar");
        result.Add(path);
    }

    private void _AddLwjglUnsafeAgent(List<string> result)
    {
        if (settings.DisableLwjglUnsafeAgent)
            return;

        var version = libraries
            .Where(library => !library.IsNative)
            .Select(library => library.MavenId.Split(':'))
            .Where(parts => parts.Length >= 3
                && parts[0].Equals("org.lwjgl", StringComparison.OrdinalIgnoreCase)
                && parts[1].Equals("lwjgl", StringComparison.OrdinalIgnoreCase))
            .Select(parts => parts[2])
            .FirstOrDefault();
        if (version != "3.4.1")
            return;

        var path = resources.TryExtract(
            "Resources/lwjgl-unsafe-agent.jar",
            "lwjgl-unsafe-agent.jar");
        if (path is not null)
            result.Insert(0, $"-javaagent:{path}");
    }

    private static List<string> _Deduplicate(List<string> tokens)
    {
        var result = new List<string>();
        foreach (
            var normalized in
            from token in tokens
            select token.Trim().Replace("McEmu= ", "McEmu=")
            into normalized
            where normalized.Length != 0
                && normalized != "-XX:MaxDirectMemorySize=256M"
            where !result.Contains(normalized, StringComparer.Ordinal)
            select normalized)
            result.Add(normalized);

        return result;
    }
}