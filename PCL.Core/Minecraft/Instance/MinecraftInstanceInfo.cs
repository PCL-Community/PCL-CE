using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCL.Core.Minecraft.Instance;

/// <summary>实例的原版版本与加载器信息。</summary>
public sealed partial class MinecraftInstanceInfo
{
    public const string UnknownVanillaName = "Unknown";

    public string VanillaName { get; set; } = UnknownVanillaName;
    public Version Vanilla { get; set; } = new(9999, 0, 0);

    public bool Reliable { get; set; } = true;

    public bool HasForge { get; set; }
    public bool HasNeoForge { get; set; }
    public bool HasCleanroom { get; set; }
    public bool HasFabric { get; set; }
    public bool HasQuilt { get; set; }
    public bool HasLegacyFabric { get; set; }
    public bool HasLiteLoader { get; set; }
    public bool HasOptiFine { get; set; }
    public bool HasLabyMod { get; set; }

    public string? Forge { get; set; }
    public string? NeoForge { get; set; }
    public string? Cleanroom { get; set; }
    public string? Fabric { get; set; }
    public string? Quilt { get; set; }
    public string? LegacyFabric { get; set; }
    public string? OptiFine { get; set; }
    public string? LabyMod { get; set; }

    public bool Valid => Vanilla.Major < 1000;
    public int Drop => Valid ? Vanilla.Major * 10 + Vanilla.Minor : 209;
    public bool HasForgelike => HasForge || HasNeoForge || HasCleanroom;
    public bool HasFabriclike => HasFabric || HasQuilt || HasLegacyFabric;

    public bool Moddable =>
        HasFabric
        || HasLegacyFabric
        || HasQuilt
        || HasForge
        || HasLiteLoader
        || HasNeoForge
        || HasCleanroom
        || HasLabyMod;

    public int OptiFineCode
    {
        get
        {
            if (string.IsNullOrEmpty(OptiFine)
                || OptiFine.Length < 2
                || !char.IsAsciiLetter(OptiFine[0])
                || !char.IsAsciiDigit(OptiFine[1]))
                return 0;

            var result = char.ToUpperInvariant(OptiFine[0]) - 'A' + 1;
            result *= 100;
            var numberMatch = _OptiFineNumberRegex().Match(OptiFine[1..]);
            result += numberMatch.Success ? (int)MinecraftVersionHelper.Val(numberMatch.Value) : 0;
            result *= 100;

            if (OptiFine.Contains("pre", StringComparison.OrdinalIgnoreCase))
                result += 50;
            if (OptiFine.Contains("pre", StringComparison.OrdinalIgnoreCase)
                || OptiFine.Contains("beta", StringComparison.OrdinalIgnoreCase))
            {
                var preMatch = _OptiFinePreNumberRegex().Match(OptiFine.ToLowerInvariant());
                result += preMatch.Success ? (int)MinecraftVersionHelper.Val(preMatch.Value) : 1;
            }
            else
            {
                result += 99;
            }

            return result;
        }
    }

    public int ForgelikeCode
    {
        get
        {
            var version = HasForgelike ? !string.IsNullOrEmpty(Forge) ? Forge : NeoForge : null;
            if (string.IsNullOrEmpty(version)) return 0;
            var matches = _VersionNumberRegex().Matches(version);
            if (matches.Count == 0) return 0;

            long[] values =
                [.. matches.Select(match => (long)MinecraftVersionHelper.Val(match.Value))];
            return values.Length switch
            {
                >= 4 => (int)(values[0] * 1_000_000 + values[1] * 10_000 + values[3]),
                3 => (int)(values[0] * 1_000_000 + values[1] * 10_000 + values[2]),
                2 => (int)(values[0] * 1_000_000 + values[1] * 10_000),
                _ => (int)(values[0] * 1_000_000)
            };
        }
    }

    public static bool IsFormatFit(string? version)
    {
        if (version is null) return false;
        if (_LegacyFormatRegex().IsMatch(version)) return true;
        var match = _ModernFormatRegex().Match(version);
        return match.Success && MinecraftVersionHelper.Val(match.Value) > 25d;
    }

    public static string DropToVersion(int drop)
    {
        return drop >= 250 ? $"{drop / 10}.{drop % 10}" : $"1.{drop / 10}";
    }

    public static int VersionToDrop(string? version, bool allowSnapshot = false)
    {
        if (string.IsNullOrEmpty(version)) return -1;
        var lower = version.ToLowerInvariant();
        if (lower.StartsWith("1.rv", StringComparison.Ordinal)) return 90;
        if (lower.StartsWith("3d shareware", StringComparison.Ordinal)) return 140;
        if (!allowSnapshot && lower.Contains('-')) return -1;

        var baseVersion = lower.Split('-')[0];
        var segments = baseVersion.Split('.');
        if (allowSnapshot
            && segments is [[_, _, 'w', ..]]
            && char.IsDigit(segments[0][0])
            && char.IsDigit(segments[0][1]))
        {
            var year = int.Parse(segments[0][..2]);
            return year switch
            {
                <= 16 => Math.Max(year * 10 - 70, 20),
                17 => 120,
                _ => Math.Min(130 + (year - 18) * 10, 210)
            };
        }

        if (segments.Length < 2) return -1;
        var major = (int)Math.Round(MinecraftVersionHelper.Val(segments[0]));
        var minor = (int)Math.Round(MinecraftVersionHelper.Val(segments[1]));
        return major switch
        {
            1 => minor * 10,
            >= 25 => major * 10 + minor,
            2 => 50,
            _ => -1
        };
    }

    public override string ToString()
    {
        var loaders = string.Empty;
        if (HasForge) loaders += $", Forge{FormatVersion(Forge)}";
        if (HasNeoForge) loaders += $", NeoForge{FormatVersion(NeoForge)}";
        if (HasCleanroom) loaders += $", Cleanroom{FormatVersion(Cleanroom)}";
        if (HasFabric) loaders += $", Fabric{FormatVersion(Fabric)}";
        if (HasLegacyFabric) loaders += $", LegacyFabric{FormatVersion(LegacyFabric)}";
        if (HasQuilt) loaders += $", Quilt{FormatVersion(Quilt)}";
        if (HasLabyMod) loaders += $", LabyMod{FormatVersion(LabyMod)}";
        if (HasOptiFine) loaders += $", OptiFine{FormatVersion(OptiFine, true)}";
        if (HasLiteLoader) loaders += ", LiteLoader";
        return string.IsNullOrEmpty(loaders) ? VanillaName : VanillaName + loaders;
    }

    public static string FormatVersion(string? version, bool normalize = false)
    {
        return string.IsNullOrEmpty(version)
            ? string.Empty
            : $" {(normalize ? version.Replace('-', ' ').Replace('_', ' ') : version)}";
    }

    [GeneratedRegex("[0-9]+")]
    private static partial Regex _OptiFineNumberRegex();

    [GeneratedRegex("(?<=(pre)|(beta))[0-9]+")]
    private static partial Regex _OptiFinePreNumberRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex _VersionNumberRegex();

    [GeneratedRegex(@"^1\.\d")]
    private static partial Regex _LegacyFormatRegex();

    [GeneratedRegex(@"^[2-9]\d\.\d+")]
    private static partial Regex _ModernFormatRegex();
}