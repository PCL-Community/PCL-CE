using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Launch;

public sealed record JavaRequirement(
    Version Min,
    Version Max,
    string? RecommendedComponent = null,
    IReadOnlySet<int>? CompatibleMajors = null);

/// <summary>根据 Minecraft 版本和加载器计算 Java 版本范围。</summary>
public sealed class JavaRequirementResolver
{
    private static readonly Version _MinAny = new(0, 0, 0, 0);
    private static readonly Version _MaxAny = new(999, 999, 999, 999);

    public static JavaRequirement Resolve(MinecraftInstance instance)
    {
        var (min, max) = (instance.Info, instance.ReleaseTime) switch
        {
            ({ Valid: false }, var r) when
                r >= new DateTime(2024, 4, 2)
                => (new Version(21, 0, 0, 0), _MaxAny),

            ({ Valid: true, Vanilla: var v }, _) when
                v >= new Version(20, 0, 5)
                => (new Version(21, 0, 0, 0), _MaxAny),

            ({ Valid: false }, var r) when
                r >= new DateTime(2021, 11, 16)
                => (new Version(17, 0, 0, 0), _MaxAny),

            ({ Valid: true, Vanilla.Major: >= 18 }, _)
                => (new Version(17, 0, 0, 0), _MaxAny),

            ({ Valid: false }, var r) when
                r >= new DateTime(2021, 5, 11)
                => (new Version(16, 0, 0, 0), _MaxAny),

            ({ Valid: true, Vanilla.Major: >= 17 }, _)
                => (new Version(16, 0, 0, 0), _MaxAny),

            (_, { Year: >= 2017 })
                => (new Version(1, 8, 0, 0), _MaxAny),

            (_, { Year: >= 2001 } r) when
                r <= new DateTime(2013, 5, 1)
                => (_MinAny, new Version(1, 8, 999, 999)),

            _ => (_MinAny, _MaxAny)
        };

        var recommended = _ApplyRecommended(instance, ref min);
        _ApplyLoaders(instance, ref min, ref max);
        var compatible = _ApplyJsonJava(instance, ref min, ref max);

        if (max < min)
            max = _MaxAny;

        return new JavaRequirement(min, max, recommended, compatible);
    }

    private static string? _ApplyRecommended(MinecraftInstance instance, ref Version min)
    {
        var code = instance.Json["javaVersion"]?["majorVersion"]?.ToObject<int>()
            ?? instance.Json["java_version"]?.ToObject<int>()
            ?? 0;
        if (code < 22)
            return null;

        min = new Version(code, 0, 0, 0);
        return instance.Json["javaVersion"]?["component"]?.ToString()
            ?? instance.Json["java_component"]?.ToString();
    }

    private static void _ApplyLoaders(MinecraftInstance instance, ref Version min, ref Version max)
    {
        var info = instance.Info;

        if (info is { HasOptiFine: true, Valid: true })
            (min, max) = info.Vanilla.Major switch
            {
                < 7 or 12
                    => (min,
                        _Min(
                            max,
                            new Version(1, 8, 999, 999))),
                >= 8 and < 12
                    => (_Max(
                            min,
                            new Version(1, 8, 0, 0)),
                        _Min(
                            max,
                            new Version(1, 8, 999, 999))),
                _ => (min, max)
            };

        if (info.HasForge)
            (min, max) = info switch
            {
                { Vanilla: var v } when
                    v >= new Version(6, 0, 1)
                    && v <= new Version(7, 0, 2)
                    => (_Max(
                            min,
                            new Version(1, 7, 0, 0)),
                        _Min(
                            max,
                            new Version(1, 7, 999, 999))),

                { Valid: false } or { Vanilla.Major: <= 12 }
                    => (min,
                        new Version(1, 8, 999, 999)),

                { Vanilla.Major: <= 14 }
                    => (_Max(
                            min,
                            new Version(1, 8, 0, 0)),
                        _Min(
                            max,
                            new Version(1, 10, 999, 999))),

                { Vanilla.Major: 15 }
                    => (_Max(
                            min,
                            new Version(1, 8, 0, 0)),
                        _Min(
                            max,
                            new Version(1, 15, 999, 999))),

                { Forge: var forge } when
                    MinecraftVersionComparer.CompareVersionGe(forge ?? string.Empty, "34.0.0")
                    && MinecraftVersionComparer.CompareVersionGe("36.2.25", forge ?? string.Empty)
                    => (min,
                        _Min(
                            max,
                            new Version(1, 8, 0, 321))),

                { Vanilla.Major: 18, HasOptiFine: true }
                    => (min,
                        _Min(
                            max,
                            new Version(1, 18, 999, 999))),

                _ => (min, max)
            };

        if (info is { HasCleanroom: true, Cleanroom: { Length: > 0 } text }
            && Version.TryParse(text.Split('-')[0], out var cleanroom))
            min = _Max(
                min,
                cleanroom < new Version(0, 5, 0, 0)
                    ? new Version(21, 0, 0, 0)
                    : new Version(25, 0, 0, 0));

        if (info is { HasFabric: true, Valid: true })
            min = info.Vanilla.Major switch
            {
                >= 15 and <= 16
                    => _Max(
                        min,
                        new Version(1, 8, 0, 0)),
                >= 18
                    => _Max(
                        min,
                        new Version(1, 17, 0, 0)),
                _ => min
            };

        if (info is { HasLiteLoader: true, Valid: true })
            max = _Min(
                max,
                new Version(8, 999, 999, 999));

        if (info.HasLabyMod)
            (min, max) = (_Max(
                    min,
                    new Version(21, 0, 0, 0)),
                _MaxAny);
    }

    private static IReadOnlySet<int>? _ApplyJsonJava(
        MinecraftInstance instance,
        ref Version min,
        ref Version max)
    {
        if (instance.Json["javaVersion"]?["majorVersion"] is { } majorNode)
        {
            var major = (int)Math.Round(MinecraftVersionHelper.Val(majorNode.ToString()));
            var required = major <= 8
                ? new Version(1, major, 0, 0)
                : new Version(major, 0, 0, 0);
            min = _Max(min, required);
            if (max < min) max = _MaxAny;
        }

        if (instance.Json["compatibleJavaMajors"] is not JsonArray majorsNode)
            return null;

        var majors = majorsNode
            .Select(static node => (int)Math.Round(MinecraftVersionHelper.Val(node?.ToString())))
            .Where(static major => major > 0)
            .Distinct()
            .OrderBy(static major => major)
            .ToHashSet();

        if (majors.Count == 0)
            return null;

        var compatibleMin = _ToCompatibleVersion(majors.Min(), false);
        var compatibleMax = _ToCompatibleVersion(majors.Max(), true);
        var intersectMin = _Max(compatibleMin, min);
        var intersectMax = _Min(compatibleMax, max);

        (min, max) = intersectMax < intersectMin
            ? (compatibleMin, compatibleMax)
            : (intersectMin, intersectMax);

        return majors;
    }

    private static Version _ToCompatibleVersion(int major, bool isMax)
    {
        return (major, isMax) switch
        {
            (<= 8, false)
                => new Version(1, major, 0, 0),
            (<= 8, true)
                => new Version(1, major, 999, 999),
            (_, false)
                => new Version(major, 0, 0, 0),
            (_, true)
                => new Version(major, 999, 0, 0)
        };
    }

    private static Version _Max(Version left, Version right)
    {
        return left > right ? left : right;
    }

    private static Version _Min(Version left, Version right)
    {
        return left < right ? left : right;
    }
}