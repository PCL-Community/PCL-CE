using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PCL;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Platform;

if (args is ["--verify-release-trust", var channel])
{
    var store = Environment.GetEnvironmentVariable("PCL_APIV3_TRUST_STORE");
    var project = Environment.GetEnvironmentVariable("PCL_APIV3_PROJECT");
    if (string.IsNullOrWhiteSpace(store))
    {
        Console.Error.WriteLine("APIV3_TRUST_STORE 未配置。");
        return 1;
    }

    try
    {
        ApiV3TrustStore
            .FromJson(store)
            .RequireChannel(
                string.IsNullOrWhiteSpace(project) ? ApiV3Options.DefaultProject : project.Trim(),
                channel);
        return 0;
    }
    catch (Exception)
    {
        Console.Error.WriteLine("更新频道授权无效或已过期，请检查 APIV3_TRUST_STORE。");
        return 1;
    }
}

var errors = new List<string>();
CheckReferences(
    typeof(Basics).Assembly,
    "PresentationFramework",
    "PresentationCore",
    "WindowsBase",
    "Avalonia",
    "PCL.Platform",
    "PCL.Core.UI",
    "PCL.Launcher",
    "PCL.Launcher.Core");
CheckReferences(
    typeof(LauncherCommon).Assembly,
    "PresentationFramework",
    "PresentationCore",
    "WindowsBase");
CheckReferences(
    typeof(PlatformModuleFactory).Assembly,
    "Avalonia",
    "PCL.Core.UI");
CheckReferences(
    typeof(UiModuleFactory).Assembly,
    "PCL.Platform",
    "PCL.Launcher",
    "PCL.Launcher.Core");
CheckDirectorySupport();
CheckServices();
var inputs = Assembly
    .GetExecutingAssembly()
    .GetCustomAttributes<AssemblyMetadataAttribute>();
var logs = inputs.Where(input =>
    input.Key.StartsWith("PlatformLog.", StringComparison.Ordinal));
if (!logs.Any())
    errors.Add("未获取平台诊断日志的路径。");

foreach (var log in logs)
    CheckPlatformDiagnostics(log.Value!);

var symbols = inputs
    .Where(input => input.Key.StartsWith("LauncherSymbols.", StringComparison.Ordinal))
    .Select(input => input.Value!.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
    .ToArray();
ResourceChecks.Run(errors, symbols);

errors.ForEach(Console.Error.WriteLine);
Console.WriteLine($"仓库检查完成，共发现 {errors.Count} 项错误。");
return errors.Count == 0 ? 0 : 1;

void CheckPlatformDiagnostics(string path)
{
    if (!File.Exists(path))
    {
        errors.Add($"缺少编译器诊断日志 {path}，请重新构建相应项目。");
        return;
    }

    using var stream = File.OpenRead(path);
    using var log = JsonDocument.Parse(stream);
    foreach (
        var result in log
            .RootElement.GetProperty("runs")
            .EnumerateArray()
            .SelectMany(run => run.GetProperty("results").EnumerateArray()))
    {
        if (!result.GetProperty("ruleId").ValueEquals("PCL1005")
            || !result.TryGetProperty("suppressions", out var suppressions)
            || suppressions.GetArrayLength() == 0)
            continue;

        var location = result
            .GetProperty("locations")[0]
            .GetProperty("physicalLocation");
        var uri = location
            .GetProperty("artifactLocation")
            .GetProperty("uri")
            .GetString()!;
        var file = Uri.TryCreate(uri, UriKind.Absolute, out var source) && source.IsFile
            ? Path.GetRelativePath(Environment.CurrentDirectory, source.LocalPath)
            : uri;
        var line = location
            .GetProperty("region")
            .GetProperty("startLine")
            .GetInt32();
        var message = result
            .GetProperty("message")
            .GetProperty("text")
            .GetString();
        errors.Add($"{file}({line}) PCL1005: {message}");
    }
}

void CheckReferences(Assembly assembly, params string[] forbidden)
{
    using var stream = File.OpenRead(assembly.Location);
    using var reader = new PEReader(stream);
    var metadata = reader.GetMetadataReader();
    errors.AddRange(
        from handle in metadata.AssemblyReferences
        select metadata.GetString(metadata.GetAssemblyReference(handle).Name)
        into name
        where forbidden.Contains(name, StringComparer.OrdinalIgnoreCase)
            || (forbidden.Contains("Avalonia")
                && name.StartsWith("Avalonia.", StringComparison.OrdinalIgnoreCase))
        select $"{assembly.GetName().Name} 不得引用 {name}。");
}

void CheckDirectorySupport()
{
    var type = typeof(Directories);
    errors.AddRange(
        from member in type
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.Name is nameof(Directories.CanWrite)
                or nameof(Directories.CanWriteAsync)
                or nameof(Directories.EnsureWritable)
                or nameof(Directories.EnsureWritableAsync))
            .Cast<MemberInfo>()
            .Append(type)
        let supported = member.GetCustomAttributes<SupportedOSPlatformAttribute>().ToArray()
        where supported.Length > 0
            && supported.All(attr => attr.PlatformName.StartsWith(
                "windows",
                StringComparison.OrdinalIgnoreCase))
        select $"{type.FullName}.{member.Name} 不应仅支持 Windows。");
}

void CheckServices()
{
    Type[] required =
    [
        typeof(IPlatformPathService),
        typeof(ILaunchScriptService),
        typeof(IServerLaunchScriptService),
        typeof(IShellCommandService),
        typeof(IProcessEnvironmentService),
        typeof(IMinecraftPlatformRules),
        typeof(IJavaPlatformInfo),
        typeof(IRecycleBinService),
        typeof(IRuntimeEnvironmentService),
        typeof(IExternalCommandRunner),
        typeof(INativeUpdateSession),
        typeof(ISystemRepository),
        typeof(IElevationService),
        typeof(IProcessLauncher),
        typeof(IScrollGestureService)
    ];
    foreach (
        var kind in new[]
        {
            PlatformDetector.Detect(),
            PlatformKind.Linux
        }.Distinct())
    {
        using var provider =
            new ServiceCollection().AddPlatformServices(kind).BuildServiceProvider();
        foreach (var service in required)
            try
            {
                provider.GetRequiredService(service);
            }
            catch (Exception ex)
            {
                errors.Add($"{kind} 无法解析 {service.Name}。{ex.Message}");
            }
    }
}