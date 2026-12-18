using PCL.Core.App;

namespace PCL;

public static partial class InstanceList
{
    /// <summary>任一实例缓存无效时返回 null 以完整重载。</summary>
    private static List<MinecraftInstance>? LoadMinecraftInstancesFromCache(string path)
    {
        var instances = new List<MinecraftInstance>();
        foreach (var instanceFolder in EnumerateInstanceFolders(path))
        {
            MinecraftInstance? instance;
            try
            {
                instance = RestoreFromCache(instanceFolder);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"读取实例加载缓存失败（{instanceFolder}）");
                return null;
            }

            if (instance is null)
                return null;
            instances.Add(instance);
        }

        return instances.Count == 0 ? null : instances;
    }

    private static MinecraftInstance? RestoreFromCache(string instanceFolder)
    {
        var instance = MinecraftInstanceService.FromName(
            instanceFolder);
        var instanceCfg = States.Instance;
        var hasCachedInfo = false;

        if (!instanceCfg.StateConfig.IsDefault(instance.Directory))
            instance.State = (MinecraftInstanceState)instanceCfg
                .State[instance.Directory];

        if (instance.State != MinecraftInstanceState.Error
            && !instanceCfg.VanillaVersionNameConfig
                .IsDefault(instance.Directory)
            && !instanceCfg.VanillaVersionConfig
                .IsDefault(instance.Directory))
        {
            var instanceInfo = new MinecraftInstanceInfo
            {
                Fabric = instanceCfg.FabricVersion[instance.Directory],
                LegacyFabric = instanceCfg
                    .LegacyFabricVersion[instance.Directory],
                Quilt = instanceCfg.QuiltVersion[instance.Directory],
                Forge = instanceCfg.ForgeVersion[instance.Directory],
                LabyMod = instanceCfg.LabyModVersion[instance.Directory],
                NeoForge = instanceCfg.NeoForgeVersion[instance.Directory],
                Cleanroom = instanceCfg.CleanroomVersion[instance.Directory],
                OptiFine = instanceCfg.OptiFineVersion[instance.Directory],
                HasLiteLoader = instanceCfg.HasLiteLoader[instance.Directory],
                VanillaName = instanceCfg.VanillaVersionName[instance.Directory],
                Vanilla = new Version(
                    instanceCfg.VanillaVersion[instance.Directory])
            };
            instanceInfo.HasFabric = !string.IsNullOrEmpty(instanceInfo.Fabric);
            instanceInfo.HasLegacyFabric =
                !string.IsNullOrEmpty(instanceInfo.LegacyFabric);
            instanceInfo.HasQuilt = !string.IsNullOrEmpty(instanceInfo.Quilt);
            instanceInfo.HasForge = !string.IsNullOrEmpty(instanceInfo.Forge);
            instanceInfo.HasNeoForge = !string.IsNullOrEmpty(instanceInfo.NeoForge);
            instanceInfo.HasCleanroom =
                !string.IsNullOrEmpty(instanceInfo.Cleanroom);
            instanceInfo.HasOptiFine = !string.IsNullOrEmpty(instanceInfo.OptiFine);
            instanceInfo.HasLabyMod = !string.IsNullOrEmpty(instanceInfo.LabyMod);
            if (!DateTime.TryParse(
                    instanceCfg.ReleaseTime[instance.Directory],
                    out var releaseTime))
                return null;
            instance.ApplyCachedInfo(instanceInfo, releaseTime);
            hasCachedInfo = true;
        }

        if (instance.State == MinecraftInstanceState.Error)
        {
            // 重新获取实例错误信息。
            instance.State = MinecraftInstanceState.Original;
            instance.Check();
            if (instance.State == MinecraftInstanceState.Original)
            {
                LauncherCommon.Log(
                    $"[Minecraft] 实例 {instance.Name} 的错误状态已解除，重新加载缓存");
                return null;
            }
        }
        else
        {
            if (!hasCachedInfo)
            {
                LauncherCommon.Log($"[Minecraft] 实例 {instance.Name} 缺少缓存信息，重新加载");
                return null;
            }
        }

        if (string.IsNullOrEmpty(InstancePresentationService.Describe(instance).Logo))
        {
            LauncherCommon.Log($"[Minecraft] 实例 {instance.Name} 未被加载");
            return null;
        }

        return instance;
    }
}