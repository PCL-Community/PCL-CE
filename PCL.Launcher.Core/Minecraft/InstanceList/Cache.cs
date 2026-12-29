using PCL.Core.App;

namespace PCL;

public static partial class InstanceList
{
    /// <summary>任一实例缓存无效时返回 null 以完整重载。</summary>
    private static List<McInstance>? LoadMcInstancesFromCache(string path)
    {
        var instances = new List<McInstance>();
        foreach (var instanceFolder in EnumerateInstanceFolders(path))
        {
            McInstance? instance;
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

    private static McInstance? RestoreFromCache(string instanceFolder)
    {
        var instance = new McInstance(instanceFolder);
        var instanceCfg = States.Instance;
        instance.CustomDesc = instanceCfg.CustomInfo[instance.PathInstance];
        var hasCachedInfo = false;

        if (!instanceCfg.LogoPathConfig.IsDefault(instance.PathInstance))
            instance.Logo = instanceCfg.LogoPath[instance.PathInstance];

        if (!instanceCfg.ReleaseTimeConfig.IsDefault(instance.PathInstance))
            instance.releaseTime = DateTime.Parse(
                instanceCfg.ReleaseTime[instance.PathInstance]);

        if (!instanceCfg.StateConfig.IsDefault(instance.PathInstance))
            instance.state = (McInstanceState)instanceCfg
                .State[instance.PathInstance];

        if (instance.state != McInstanceState.Error
            && !instanceCfg.VanillaVersionNameConfig
                .IsDefault(instance.PathInstance))
        {
            var cachedVanillaName = instanceCfg.VanillaVersionName[instance.PathInstance];
            // 旧版缓存曾把 2013 年之前的实例统一写为 "Old"、把实验性快照写为 "pending"，需要重扫还原真实版本号
            if (string.Equals(cachedVanillaName, "Old", StringComparison.Ordinal)
                || string.Equals(cachedVanillaName, "pending", StringComparison.OrdinalIgnoreCase))
                return null;

            var instanceInfo = new McInstanceInfo
            {
                Fabric = instanceCfg.FabricVersion[instance.PathInstance],
                LegacyFabric = instanceCfg
                    .LegacyFabricVersion[instance.PathInstance],
                Quilt = instanceCfg.QuiltVersion[instance.PathInstance],
                Forge = instanceCfg.ForgeVersion[instance.PathInstance],
                LabyMod = instanceCfg.LabyModVersion[instance.PathInstance],
                NeoForge = instanceCfg.NeoForgeVersion[instance.PathInstance],
                Cleanroom = instanceCfg.CleanroomVersion[instance.PathInstance],
                OptiFine = instanceCfg.OptiFineVersion[instance.PathInstance],
                HasLiteLoader = instanceCfg.HasLiteLoader[instance.PathInstance],
                VanillaName = cachedVanillaName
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
            instance.Info = instanceInfo;
            hasCachedInfo = true;
        }

        if (instance.state == McInstanceState.Error)
        {
            // 重新获取实例错误信息。
            instance.state = McInstanceState.Original;
            instance.Check();
            if (instance.state == McInstanceState.Original)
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

            instance.MarkDescriptionLoaded();
        }

        if (string.IsNullOrEmpty(instance.Logo))
        {
            LauncherCommon.Log($"[Minecraft] 实例 {instance.Name} 未被加载");
            return null;
        }

        return instance;
    }
}
