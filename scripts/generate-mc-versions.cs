#!/usr/bin/env dotnet
#:sdk Microsoft.NET.Sdk
#:property TargetFramework=net10.0
#:property PublishAot=false
#:project ../PCL.Core/PCL.Core.csproj

using System.Runtime.CompilerServices;
using System.Text;
using PCL.Core.Minecraft.Versioning;

var preferMirror = args.Contains("--mirror", StringComparer.OrdinalIgnoreCase);
var outputArg = args.FirstOrDefault(a => !a.StartsWith('-'));
var outputPath = outputArg ?? Path.Combine(ResolveRepoRoot(), "PCL.Launcher", "Resources", "mc-versions.txt");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-CE/1.0");

var versions = await McVersionListGenerator.FetchAsync(
    (url, ct) => http.GetStringAsync(url, ct),
    preferMirror);

var content = McVersionListGenerator.FormatLines(versions);
if (outputPath == "-")
{
    Console.Out.Write(content);
    return 0;
}

var fullPath = Path.GetFullPath(outputPath);
var dir = Path.GetDirectoryName(fullPath);
if (!string.IsNullOrEmpty(dir))
    Directory.CreateDirectory(dir);

await File.WriteAllTextAsync(fullPath, content, new UTF8Encoding(false));
Console.WriteLine($"Generated {fullPath} ({versions.Count} versions).");
return 0;

static string ResolveRepoRoot([CallerFilePath] string path = "") =>
    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, ".."));
