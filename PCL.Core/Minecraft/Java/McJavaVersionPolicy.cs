using System;
using PCL.Core.Minecraft.Versioning;

namespace PCL.Core.Minecraft.Java;

/// <summary>表示闭区间形式的 Java 版本需求范围。</summary>
public readonly record struct JavaVersionRange(Version Min, Version Max)
{
    public static JavaVersionRange Unrestricted { get; } = new(
        new Version(0, 0, 0, 0),
        new Version(999, 999, 999, 999));

    /// <summary>提高下限（若传入版本高于当前下限）。</summary>
    public JavaVersionRange WithMin(Version min)
    {
        return JavaManager.NormalizeVersion(min) > JavaManager.NormalizeVersion(Min)
            ? new JavaVersionRange(min, Max)
            : this;
    }

    /// <summary>收紧上限（若传入版本低于当前上限）。</summary>
    public JavaVersionRange WithMax(Version max)
    {
        return JavaManager.NormalizeVersion(max) < JavaManager.NormalizeVersion(Max)
            ? new JavaVersionRange(Min, max)
            : this;
    }

    /// <summary>若当前上限低于下限，则解除上限约束。</summary>
    public JavaVersionRange EnsureValidUpperBound()
    {
        return JavaManager.NormalizeVersion(Max) < JavaManager.NormalizeVersion(Min)
            ? new JavaVersionRange(Min, Unrestricted.Max)
            : this;
    }
}

/// <summary>
/// 集中维护原版 Minecraft、模组加载器与安装器对应的 Java 版本支持范围策略。
/// </summary>
public static class McJavaVersionPolicy
{
    public static Version Java7Min { get; } = MinMajor(7);
    public static Version Java7Max { get; } = MaxMajor(7);
    public static Version Java8Min { get; } = MinMajor(8);
    public static Version Java8Max { get; } = MaxMajor(8);
    public static Version Java8U60 { get; } = new(1, 8, 0, 60);
    public static Version Java8U321 { get; } = new(1, 8, 0, 321);
    public static Version Java10Max { get; } = MaxMajor(10);
    public static Version Java15Max { get; } = MaxMajor(15);
    public static Version Java16Min { get; } = MinMajor(16);
    public static Version Java17Min { get; } = MinMajor(17);
    public static Version Java18Max { get; } = MaxMajor(18);
    public static Version Java21Min { get; } = MinMajor(21);
    public static Version Java25Min { get; } = MinMajor(25);

    // 仅指定 Major/Minor (0.5)，避免 3 段版本号（如 0.5.0，Revision = -1）小于 0.5.0.0。
    private static readonly Version CleanroomJava25Threshold = new(0, 5);

    /// <summary>构造指定主版本的规范下限版本（Java 8 及以下采用 1.major.0.0，Java 9+ 采用 major.0.0.0）。</summary>
    public static Version MinMajor(int major)
    {
        return major <= 8
            ? new Version(1, major, 0, 0)
            : new Version(major, 0, 0, 0);
    }

    /// <summary>构造指定主版本的规范上限版本（Java 8 及以下采用 1.major.999.999，Java 9+ 采用 major.999.999.999）。</summary>
    public static Version MaxMajor(int major)
    {
        return major <= 8
            ? new Version(1, major, 999, 999)
            : new Version(major, 999, 999, 999);
    }

    /// <summary>
    /// 按 Mojang 官方规范计算原版 Minecraft 的 Java 版本需求范围：
    /// 26.1-snapshot-1+ 需 Java 25；24w14a (1.20.5)+ 需 Java 21；1.18-pre2+ 需 Java 17；
    /// 21w19a (1.17)+ 需 Java 16；17w13a (1.12)+ 需 Java 8；1.5.2 及更早版本最高 Java 8。
    /// </summary>
    public static JavaVersionRange GetVanillaRange(
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        if (_IsUnversioned(minecraftVersion))
            return JavaVersionRange.Unrestricted;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        if (effective.CompareGe(minecraftVersion, "26.1-snapshot-1"))
            return JavaVersionRange.Unrestricted.WithMin(Java25Min);
        if (effective.CompareGe(minecraftVersion, "24w14a"))
            return JavaVersionRange.Unrestricted.WithMin(Java21Min);
        if (effective.CompareGe(minecraftVersion, "1.18-pre2"))
            return JavaVersionRange.Unrestricted.WithMin(Java17Min);
        if (effective.CompareGe(minecraftVersion, "21w19a"))
            return JavaVersionRange.Unrestricted.WithMin(Java16Min);
        if (effective.CompareGe(minecraftVersion, "17w13a"))
            return JavaVersionRange.Unrestricted.WithMin(Java8Min);
        if (effective.Compare(minecraftVersion, "1.5.2") <= 0)
            return JavaVersionRange.Unrestricted.WithMax(Java8Max);

        return JavaVersionRange.Unrestricted;
    }

    /// <summary>应用 OptiFine 对游戏运行 Java 版本的约束。</summary>
    public static JavaVersionRange ApplyOptiFineRange(
        JavaVersionRange range,
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        if (_IsUnversioned(minecraftVersion))
            return range;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        if (effective.Compare(minecraftVersion, "1.8") < 0)
            return range.WithMax(Java8Max);
        if (effective.Compare(minecraftVersion, "1.12") < 0)
            return range.WithMin(Java8Min).WithMax(Java8Max);
        if (effective.Compare(minecraftVersion, "1.13") < 0)
            return range.WithMax(Java8Max);

        return range;
    }

    /// <summary>应用 Forge 对游戏运行 Java 版本的约束。</summary>
    public static JavaVersionRange ApplyForgeRange(
        JavaVersionRange range,
        string? minecraftVersion,
        string? forgeVersion,
        bool hasOptiFine,
        McVersionTimeline? timeline = null)
    {
        if (McVersionNormalizer.IsUnknown(minecraftVersion))
            return range.WithMax(Java8Max);
        if (_IsPendingPlaceholder(minecraftVersion))
            return range;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        if (effective.IsInRange(minecraftVersion, "1.6.1", "1.7.2"))
            return range.WithMin(Java7Min).WithMax(Java7Max);
        if (effective.Compare(minecraftVersion, "1.13") < 0)
            return range.WithMax(Java8Max);
        if (effective.Compare(minecraftVersion, "1.15") < 0)
            return range.WithMin(Java8Min).WithMax(Java10Max);
        if (effective.Compare(minecraftVersion, "1.16") < 0)
            return range.WithMin(Java8Min).WithMax(Java15Max);

        if (!string.IsNullOrEmpty(forgeVersion)
            && VersionStringComparer.CompareGe(forgeVersion, "34.0.0")
            && VersionStringComparer.CompareGe("36.2.25", forgeVersion))
            return range.WithMax(Java8U321);

        if (hasOptiFine
            && effective.CompareGe(minecraftVersion, "1.18")
            && effective.Compare(minecraftVersion, "1.19") < 0)
            return range.WithMax(Java18Max);

        return range;
    }

    /// <summary>应用 Cleanroom 对游戏运行 Java 版本的约束（0.5 以下需 Java 21，0.5 及以上需 Java 25）。</summary>
    public static JavaVersionRange ApplyCleanroomRange(
        JavaVersionRange range,
        string? cleanroomVersion,
        out bool parsed)
    {
        if (string.IsNullOrEmpty(cleanroomVersion)
            || !Version.TryParse(cleanroomVersion.Split('-')[0], out var parsedVersion))
        {
            parsed = false;
            return range;
        }

        parsed = true;
        var minJava = parsedVersion < CleanroomJava25Threshold ? Java21Min : Java25Min;
        return range.WithMin(minJava).EnsureValidUpperBound();
    }

    /// <summary>应用 Fabric 对游戏运行 Java 版本的约束。</summary>
    public static JavaVersionRange ApplyFabricRange(
        JavaVersionRange range,
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        if (_IsUnversioned(minecraftVersion))
            return range;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        if (effective.CompareGe(minecraftVersion, "1.18"))
            return range.WithMin(Java17Min);
        if (effective.CompareGe(minecraftVersion, "1.15")
            && effective.Compare(minecraftVersion, "1.17") < 0)
            return range.WithMin(Java8Min);

        return range;
    }

    /// <summary>应用 LiteLoader 对游戏运行 Java 版本的约束（最高 Java 8）。</summary>
    public static JavaVersionRange ApplyLiteLoaderRange(
        JavaVersionRange range,
        string? minecraftVersion)
    {
        return _IsUnversioned(minecraftVersion)
            ? range
            : range.WithMax(Java8Max);
    }

    /// <summary>应用 LabyMod 4 对游戏运行 Java 版本的约束（至少 Java 21，并解除旧版原版上限）。</summary>
    public static JavaVersionRange ApplyLabyModRange(JavaVersionRange range)
    {
        var updated = range.WithMin(Java21Min);
        return new JavaVersionRange(updated.Min, JavaVersionRange.Unrestricted.Max);
    }

    /// <summary>获取 Forge / NeoForge / Cleanroom 官方安装器所需的最低 Java 版本。</summary>
    public static Version GetForgelikeInstallerMinJava(
        string? minecraftVersion,
        string? loaderName = null,
        string? loaderVersion = null,
        McVersionTimeline? timeline = null)
    {
        if (string.Equals(loaderName, "Cleanroom", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(loaderVersion)
                && Version.TryParse(loaderVersion.Split('-')[0], out var cleanroomVersion))
                return cleanroomVersion < CleanroomJava25Threshold ? Java21Min : Java25Min;

            return Java21Min;
        }

        if (_IsUnversioned(minecraftVersion))
            return Java8U60;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        if (effective.CompareGe(minecraftVersion, "26.1-snapshot-1"))
            return Java25Min;
        if (effective.CompareGe(minecraftVersion, "24w14a"))
            return Java21Min;
        if (effective.CompareGe(minecraftVersion, "1.18-pre2"))
            return Java17Min;
        if (effective.CompareGe(minecraftVersion, "21w19a"))
            return Java16Min;

        return Java8U60;
    }

    /// <summary>获取新版 OptiFine 安装器所需的最低 Java 版本。</summary>
    public static Version GetOptiFineInstallerMinJava(
        string? minecraftVersion,
        McVersionTimeline? timeline = null)
    {
        if (_IsUnversioned(minecraftVersion))
            return Java8Min;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        return effective.CompareGe(minecraftVersion, "26.1.2") ? Java21Min : Java8Min;
    }

    private static bool _IsUnversioned(string? minecraftVersion)
    {
        return McVersionNormalizer.IsUnknown(minecraftVersion)
            || _IsPendingPlaceholder(minecraftVersion);
    }

    private static bool _IsPendingPlaceholder(string? minecraftVersion)
    {
        return !string.IsNullOrWhiteSpace(minecraftVersion)
            && string.Equals(minecraftVersion.Trim(), "pending", StringComparison.OrdinalIgnoreCase);
    }
}
