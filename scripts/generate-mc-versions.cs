#!/usr/bin/env dotnet
#:sdk Microsoft.NET.Sdk
#:property TargetFramework=net10.0
#:property PublishAot=false
#:project ../PCL.Core/PCL.Core.csproj

using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using PCL.Core.Minecraft.Versioning;
using PCL.Core.Utils;

var repoRoot = ResolveRepoRoot();
var outputPath = Path.Combine(repoRoot, "PCL.Launcher", "Resources", "mc-versions.txt");
var primaryPreference = McVersionSourcePreference.OfficialFirst;
var uvmcPreference = McVersionSourcePreference.OfficialFirst;
var onlyIfLonger = false;
var timeoutSeconds = 30;
string? primaryFilePath = null;
string? uvmcFilePath = null;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-h":
        case "--help":
            PrintUsage(outputPath);
            return 0;
        case "-o":
        case "--output":
            if (i + 1 >= args.Length)
                return Fail("缺少 --output 参数值。");
            outputPath = args[++i];
            break;
        case "--source":
            if (i + 1 >= args.Length)
                return Fail("缺少 --source 参数值。");
            if (!TryParsePreference(args[++i], out primaryPreference))
                return Fail("无效的 --source 参数，可选值：auto | official | mirror | official-only | mirror-only");
            break;
        case "--uvmc":
            if (i + 1 >= args.Length)
                return Fail("缺少 --uvmc 参数值。");
            if (!TryParsePreference(args[++i], out uvmcPreference))
                return Fail("无效的 --uvmc 参数，可选值：auto | official | mirror | official-only | mirror-only");
            break;
        case "--only-if-longer":
            onlyIfLonger = true;
            break;
        case "--timeout":
            if (i + 1 >= args.Length
                || !int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out timeoutSeconds)
                || timeoutSeconds <= 0)
                return Fail("无效的 --timeout 参数，应为正整数秒数。");
            break;
        case "--from-files":
            if (i + 2 >= args.Length)
                return Fail("缺少 --from-files 的两个文件路径参数（PRIMARY_JSON UVMC_JSON）。");
            primaryFilePath = args[++i];
            uvmcFilePath = args[++i];
            break;
        default:
            return Fail($"未知参数：{args[i]}");
    }
}

IReadOnlyList<string> versions;
string primarySource;
string uvmcSource;

try
{
    if (primaryFilePath is not null && uvmcFilePath is not null)
    {
        var primaryManifest = (JsonObject)JsonCompat.ParseNode(
            await File.ReadAllTextAsync(primaryFilePath, Encoding.UTF8).ConfigureAwait(false));
        var uvmcManifest = (JsonObject)JsonCompat.ParseNode(
            await File.ReadAllTextAsync(uvmcFilePath, Encoding.UTF8).ConfigureAwait(false));
        versions = McVersionTimelineBuilder.BuildFromManifests(primaryManifest, uvmcManifest);
        primarySource = primaryFilePath;
        uvmcSource = uvmcFilePath;
    }
    else
    {
        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };
        httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("PCL-CE-McVersionListGenerator", "1.0"));

        var result = await McVersionManifestFetcher.FetchAsync(
            httpClient,
            primaryPreference,
            uvmcPreference).ConfigureAwait(false);
        versions = result.Versions;
        primarySource = result.PrimarySourceUrl;
        uvmcSource = result.UvmcSourceUrl;
    }
}
catch (Exception ex)
{
    return Fail($"生成权威 MC 版本清单失败：{ex.Message}");
}

var formatted = McVersionTimelineBuilder.FormatLines(versions);

if (outputPath == "-")
{
    Console.Out.Write(formatted);
    return 0;
}

var resolvedOutput = Path.GetFullPath(outputPath);
if (onlyIfLonger && File.Exists(resolvedOutput))
{
    var existingCount = McVersionTimelineBuilder.ParseLines(
        await File.ReadAllTextAsync(resolvedOutput, Encoding.UTF8).ConfigureAwait(false)).Count;
    if (versions.Count <= existingCount)
    {
        Console.WriteLine(
            $"跳过写入：最新清单共 {versions.Count} 行，未超过现有文件 {existingCount} 行（{resolvedOutput}）。");
        return 0;
    }
}

var directory = Path.GetDirectoryName(resolvedOutput);
if (!string.IsNullOrEmpty(directory))
    Directory.CreateDirectory(directory);

var tempPath = $"{resolvedOutput}.{Guid.NewGuid():N}.tmp";
try
{
    await File.WriteAllTextAsync(tempPath, formatted, new UTF8Encoding(false)).ConfigureAwait(false);
    File.Move(tempPath, resolvedOutput, overwrite: true);
}
finally
{
    if (File.Exists(tempPath))
        File.Delete(tempPath);
}

Console.WriteLine(
    $"已生成 MC 版本清单：{resolvedOutput}（共 {versions.Count} 个版本，主源：{primarySource}，UVMC：{uvmcSource}）。");
return 0;

static string ResolveRepoRoot([CallerFilePath] string scriptPath = "")
{
    var scriptDir = Path.GetDirectoryName(scriptPath);
    return string.IsNullOrEmpty(scriptDir)
        ? Environment.CurrentDirectory
        : Path.GetFullPath(Path.Combine(scriptDir, ".."));
}

static bool TryParsePreference(string raw, out McVersionSourcePreference preference)
{
    switch (raw.Trim().ToLowerInvariant())
    {
        case "auto":
        case "official":
        case "official-first":
            preference = McVersionSourcePreference.OfficialFirst;
            return true;
        case "mirror":
        case "mirror-first":
            preference = McVersionSourcePreference.MirrorFirst;
            return true;
        case "official-only":
            preference = McVersionSourcePreference.OfficialOnly;
            return true;
        case "mirror-only":
            preference = McVersionSourcePreference.MirrorOnly;
            return true;
        default:
            preference = default;
            return false;
    }
}

static int Fail(string message)
{
    Console.Error.WriteLine($"[mc-versions] {message}");
    return 1;
}

static void PrintUsage(string defaultOutput)
{
    Console.WriteLine(
        $"""
         用法：dotnet run scripts/generate-mc-versions.cs -- [选项]

         选项：
           -o, --output <path>                 输出文件路径（默认：{defaultOutput}；传 - 输出到标准输出）
           --source <mode>                     主源偏好：auto | official | mirror | official-only | mirror-only（默认：auto）
           --uvmc <mode>                       UVMC 源偏好：auto | official | mirror | official-only | mirror-only（默认：auto）
           --only-if-longer                    仅当生成结果行数多于现有目标文件时才覆盖写入
           --timeout <seconds>                 单个 HTTP 请求超时秒数（默认：30）
           --from-files <primary> <uvmc>       离线模式：从本地两个 manifest JSON 文件生成
           -h, --help                          显示帮助信息
         """);
}
