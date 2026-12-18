using System.IO;
using System.Linq;

namespace PCL.Core.Minecraft.Instance;

/// <summary>实例版本隔离设置的显式快照。</summary>
public sealed record InstanceIsolationSettings(
    int? VersionArgumentIndie = null,
    bool? VersionArgumentIndieV2 = null,
    int IndieSolutionV2 = 4,
    bool ManuallyModable = false)
{
    public static InstanceIsolationSettings Default { get; } = new();
}

/// <summary>实例路径与版本隔离策略。</summary>
public static class MinecraftInstancePaths
{
    public static string EnsureTrailingSeparator(string path)
    {
        return path.EndsWith(Path.DirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;
    }

    public static string ResolveWorkingDirectory(
        string instanceDirectory,
        string gameDirectory,
        bool modable,
        bool isRelease,
        InstanceIsolationSettings? settings = null)
    {
        settings ??= InstanceIsolationSettings.Default;
        instanceDirectory = EnsureTrailingSeparator(Path.GetFullPath(instanceDirectory));
        gameDirectory = EnsureTrailingSeparator(Path.GetFullPath(gameDirectory));

        if (settings.VersionArgumentIndie is > 0)
            return settings.VersionArgumentIndie == 1 ? instanceDirectory : gameDirectory;
        if (settings.VersionArgumentIndieV2 is { } explicitV2)
            return explicitV2 ? instanceDirectory : gameDirectory;

        var mods = Path.Combine(instanceDirectory, "mods");
        var saves = Path.Combine(instanceDirectory, "saves");
        var hasContent = (Directory.Exists(mods) && Directory.EnumerateFiles(mods).Any())
            || (Directory.Exists(saves) && Directory.EnumerateDirectories(saves).Any());

        var isolate = hasContent
            || settings.IndieSolutionV2 switch
            {
                0 => false,
                1 => modable || settings.ManuallyModable,
                2 => !isRelease,
                3 => modable || settings.ManuallyModable || !isRelease,
                _ => true
            };

        return isolate ? instanceDirectory : gameDirectory;
    }
}