using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.InstanceCategories;

namespace PCL;

/// <summary>应用层的实例解析、缓存和隔离设置服务。</summary>
public static class MinecraftInstanceService
{
    public static MinecraftInstance FromName(string name, string? gameDirectory = null)
    {
        if (Path.IsPathRooted(name))
            return new MinecraftInstance(name, gameDirectory, CreateIsolationSettings(name));

        var folder = gameDirectory;
        if (string.IsNullOrWhiteSpace(folder))
        {
            var selected = States.Game.SelectedFolder;

            if (string.IsNullOrWhiteSpace(selected))
                selected = GameFolders.mcFolderSelected;
            if (!string.IsNullOrWhiteSpace(selected) && selected.Contains('$'))
                selected = selected.Replace("$", Paths.Data, StringComparison.Ordinal);

            folder = string.IsNullOrWhiteSpace(selected)
                ? LauncherPaths.DefaultMinecraftDirectory
                : selected;
        }

        var instanceDirectory = Path.Combine(folder, "versions", name);
        return new MinecraftInstance(
            instanceDirectory,
            folder,
            CreateIsolationSettings(instanceDirectory));
    }

    public static void SaveCache(MinecraftInstance instance)
    {
        var states = States.Instance;
        states.State[instance.Directory] = (int)instance.State;
        if (instance.State == MinecraftInstanceState.Error)
            return;

        states.ReleaseTime[instance.Directory] = instance.ReleaseTime.ToString("O");
        var info = instance.Info;
        states.FabricVersion[instance.Directory] = info.Fabric ?? "";
        states.LegacyFabricVersion[instance.Directory] = info.LegacyFabric ?? "";
        states.QuiltVersion[instance.Directory] = info.Quilt ?? "";
        states.LabyModVersion[instance.Directory] = info.LabyMod ?? "";
        states.OptiFineVersion[instance.Directory] = info.OptiFine ?? "";
        states.HasLiteLoader[instance.Directory] = info.HasLiteLoader;
        states.ForgeVersion[instance.Directory] = info.Forge ?? "";
        states.NeoForgeVersion[instance.Directory] = info.NeoForge ?? "";
        states.CleanroomVersion[instance.Directory] = info.Cleanroom ?? "";
        states.VanillaVersionName[instance.Directory] = info.VanillaName;
        states.VanillaVersion[instance.Directory] = info.Vanilla.ToString();
    }

    public static InstanceIsolationSettings CreateIsolationSettings(string instanceDirectory)
    {
        var key = MinecraftInstancePaths.EnsureTrailingSeparator(instanceDirectory);
        int? legacy = null;
        bool? explicitV2 = null;
        try
        {
            if (ConfigService.TryGetConfigItemNoType(
                    "VersionArgumentIndie",
                    out var v1)
                && !v1.IsDefault(key))
            {
                var value = (int)v1.GetValueNoType(key);
                if (value > 0) legacy = value;
            }

            if (ConfigService.TryGetConfigItemNoType("VersionArgumentIndieV2", out var v2)
                && !v2.IsDefault(key))
                explicitV2 = (bool)v2.GetValueNoType(key);
        }
        catch
        {
            // 配置服务未初始化时使用默认隔离策略。
        }

        var solution = 4;
        try
        {
            solution = Config.Launch.IndieSolutionV2;
        }
        catch
        {
            // 配置未初始化时使用默认隔离策略。
        }

        var manuallyModable = false;
        try
        {
            manuallyModable = StatesInstanceCategoryStore.ReadPlacement(key)
                == BuiltInInstanceGroup.Modable.Key;
        }
        catch
        {
            // 状态服务未初始化时忽略手动归属。
        }

        return new InstanceIsolationSettings(legacy, explicitV2, solution, manuallyModable);
    }
}