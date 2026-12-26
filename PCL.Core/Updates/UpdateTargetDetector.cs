using System;
using System.IO;
using System.Runtime.InteropServices;
using PCL.Core.App;
using PCL.Core.Platform;

namespace PCL.Core.Updates;

/// <summary>检测当前运行环境对应的 APIv3 更新目标与安装模式。</summary>
public static class UpdateTargetDetector
{
    [AllowPlatformKind("识别当前宿主系统以选择更新包。")]
    public static UpdateTarget DetectCurrent()
    {
        var platform = PlatformDetector.Detect();
        var arch = RuntimeInformation.ProcessArchitecture;
        var package = platform == PlatformKind.Linux
            && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FLATPAK_ID"))
                ? "flatpak"
                : Paths.PackageKind;
        return Detect(platform, arch, package, Basics.ExecutablePath);
    }

    [AllowPlatformKind("根据目标平台、架构和安装包类型选择更新方式。")]
    public static UpdateTarget Detect(
        PlatformKind platform,
        Architecture architecture,
        string? packageKind,
        string? executablePath)
    {
        var archSlug = architecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X64 => "x64",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(archSlug))
            return new UpdateTarget(
                _ToPlatformSlug(platform),
                architecture.ToString().ToLowerInvariant(),
                "unsupported",
                UpdateInstallMode.Unsupported);

        var normalizedKind = packageKind?.Trim().ToLowerInvariant();

        switch (platform)
        {
            case PlatformKind.Windows:
                // Windows Portable 使用单文件分发（.zip 内单 .exe 或单文件）
                return new UpdateTarget(
                    "windows",
                    archSlug,
                    "portable",
                    UpdateInstallMode.SingleFile);

            case PlatformKind.Linux:
                if (normalizedKind is "deb" or "rpm" or "flatpak")
                    return new UpdateTarget(
                        "linux",
                        archSlug,
                        normalizedKind,
                        UpdateInstallMode.PackageManagerOnly,
                        "tar-gz");

                return new UpdateTarget(
                    "linux",
                    archSlug,
                    "tar-gz",
                    UpdateInstallMode.Directory);

            case PlatformKind.MacOs:
            {
                var isTranslocated = IsMacAppTranslocated(executablePath);
                return normalizedKind == "macos-dmg"
                    ? new UpdateTarget(
                        "macos",
                        archSlug,
                        "macos-dmg",
                        UpdateInstallMode.ExternalSparkle,
                        "macos-app",
                        isTranslocated)
                    : new UpdateTarget(
                        "macos",
                        archSlug,
                        "macos-app",
                        UpdateInstallMode.MacAppBundle,
                        IsAppTranslocated: isTranslocated);
            }

            default:
                return new UpdateTarget(
                    _ToPlatformSlug(platform),
                    archSlug,
                    "unsupported",
                    UpdateInstallMode.Unsupported);
        }
    }

    public static bool IsMacAppTranslocated(string? executablePath)
    {
        return !string.IsNullOrWhiteSpace(executablePath)
            && executablePath.Contains("/AppTranslocation/", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ResolveMacAppBundlePath(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return null;

        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(executablePath));
            if (string.IsNullOrEmpty(dir))
                return null;

            var bundle = Path.GetFullPath(Path.Combine(dir, "..", ".."));
            return Directory.Exists(bundle)
                && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                    ? bundle
                    : null;
        }
        catch
        {
            return null;
        }
    }

    [AllowPlatformKind("将目标平台转换为 APIv3 清单中的平台标识。")]
    private static string _ToPlatformSlug(PlatformKind kind)
    {
        return kind switch
        {
            PlatformKind.Windows => "windows",
            PlatformKind.Linux => "linux",
            PlatformKind.MacOs => "macos",
            _ => "unknown"
        };
    }
}