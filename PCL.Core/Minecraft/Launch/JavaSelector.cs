using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Java.UserPreference;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Launch;

public interface IJavaSelector
{
    Task<JavaEntry?> SelectAsync(
        MinecraftInstance? instance,
        JavaRequirement requirement,
        ILaunchSettings settings,
        bool enforceVersionRange = false,
        CancellationToken cancellationToken = default);

    Task RefreshAsync();
}

/// <summary>按实例偏好、全局偏好和自动扫描顺序选择 Java。</summary>
public sealed class JavaSelector(JavaManager? manager = null) : IJavaSelector
{
    private JavaManager _Manager => manager ?? JavaService.JavaManager;

    public async Task RefreshAsync()
    {
        await _Manager.ScanJavaAsync(true).ConfigureAwait(false);
        _Manager.CheckAllAvailability();
    }

    public async Task<JavaEntry?> SelectAsync(
        MinecraftInstance? instance,
        JavaRequirement requirement,
        ILaunchSettings settings,
        bool enforceVersionRange = false,
        CancellationToken cancellationToken = default)
    {
        var javaManager = _Manager;
        var instancePreference = instance is null
            ? null
            : GetInstancePreference(settings.InstanceJava);
        var selected = instancePreference switch
        {
            ExistingJava existing => javaManager.AddOrGet(existing.JavaExePath),
            UseRelativePath relative => _GetRelativeJava(javaManager, relative.RelativePath),
            _ => null
        };

        if (selected is { IsEnabled: true }
            && _IsSuitable(selected, requirement, enforceVersionRange))
            return selected;

        var globalPath = settings.SelectedJava;
        if (!string.IsNullOrWhiteSpace(globalPath))
        {
            var global = javaManager.AddOrGet(globalPath.Trim());
            if (global is { IsEnabled: true }
                && _IsSuitable(global, requirement, enforceVersionRange))
                return global;
        }

        javaManager.CheckAllAvailability();
        var candidates = await javaManager
            .SelectSuitableJavaAsync(requirement.Min, requirement.Max, cancellationToken)
            .ConfigureAwait(false);
        if (requirement.CompatibleMajors is { Count: > 0 } majors)
            candidates =
            [
                .. candidates.Where(candidate => majors.Contains(
                    JavaManager.NormalizeVersion(candidate.Installation.Version).Major))
            ];

        var result = candidates.FirstOrDefault();
        if (result is null)
        {
            await javaManager
                .ScanJavaAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            candidates = await javaManager
                .SelectSuitableJavaAsync(requirement.Min, requirement.Max, cancellationToken)
                .ConfigureAwait(false);
            if (requirement.CompatibleMajors is { Count: > 0 } majors2)
                candidates =
                [
                    .. candidates.Where(candidate => majors2.Contains(
                        JavaManager.NormalizeVersion(candidate.Installation.Version).Major))
                ];
            result = candidates.FirstOrDefault();
        }

        return result;
    }

    public static string? GetDownloadCode(JavaRequirement requirement)
    {
        if (requirement.CompatibleMajors is { Count: > 0 } majors)
        {
            var candidate = majors
                .Where(major =>
                    _ToRange(major).Max >= requirement.Min
                    && _ToRange(major).Min <= requirement.Max)
                .OrderBy(major => major)
                .FirstOrDefault();
            if (candidate >= 8)
                return candidate.ToString();
        }

        if (requirement.Max < new Version(1, 8, 0, 0))
            return null;

        return requirement.Min >= new Version(1, 9)
            ? requirement.Min.Major.ToString()
            : "8";
    }

    private static (Version Min, Version Max) _ToRange(int major)
    {
        return major <= 8
            ? (new Version(1, major, 0, 0),
                new Version(1, major, 999, 999))
            : (new Version(major, 0, 0, 0),
                new Version(major, 999, 999, 999));
    }

    private static bool _IsSuitable(JavaEntry entry, JavaRequirement requirement, bool enforce)
    {
        return (entry.Installation, requirement) switch
        {
            ({ IsStillAvailable: false }, _)
                => false,

            ({ Version: var version },
                { Min: var min, Max: var max }) when
                enforce
                && !JavaManager.IsVersionSuitable(version, min, max)
                => false,

            ({ Version: var version },
                { CompatibleMajors: { Count: > 0 } majors }) when
                !majors.Contains(JavaManager.NormalizeVersion(version).Major)
                => false,

            _ => true
        };
    }

    private static JavaEntry? _GetRelativeJava(JavaManager manager, string relativePath)
    {
        var absolute = Path.GetFullPath(Path.Combine(Basics.ExecutableDirectory, relativePath));
        return !Files.IsPathWithinDirectory(absolute, Basics.ExecutableDirectory)
            ? null
            : manager.Get(absolute);
    }

    public static JavaPreference GetInstancePreference(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new AutoSelect();
        try
        {
            var preference = JsonSerializer.Deserialize<JavaPreference>(
                raw,
                JsonCompat.SerializerOptions);
            if (preference is not null)
                return preference;
        }
        catch (JsonException)
        {
            // 兼容旧版本的纯路径写法。
        }

        var trimmed = raw.Trim();
        return trimmed == "使用全局设置"
            ? new UseGlobalPreference()
            : new ExistingJava(trimmed);
    }
}