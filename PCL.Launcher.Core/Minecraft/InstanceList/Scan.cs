using PCL.Core.App.Localization;
using PCL.InstanceCategories;

namespace PCL;

public static partial class InstanceList
{
    private static List<McInstance> LoadMcInstancesWithoutCache(DirectoryInfo[] folders)
    {
        return
        [
            .. EnumerateInstanceFolders(folders).Select(folder => new McInstance(folder).Load())
        ];
    }

    /// <summary>跳过空文件夹、非实例文件夹与要求忽略的实例。</summary>
    private static IEnumerable<string> EnumerateInstanceFolders(DirectoryInfo[] folders)
    {
        foreach (var folder in folders)
        {
            if (mcInstanceListLoader.IsAborted)
                yield break;

            if (!File.Exists(Path.Combine(folder.FullName, $"{folder.Name}.json")))
            {
                if (folder.Name is "cache" or "BLClient" or "PCL")
                {
                    LauncherCommon.Log($"[Minecraft] 跳过可能不是实例文件夹的项目：{folder.FullName}");
                    continue;
                }

                if (!folder.EnumerateFiles().Any())
                {
                    LauncherCommon.Log($"[Minecraft] 跳过空文件夹：{folder.FullName}");
                    continue;
                }
            }

            var instanceFolder = folder.FullName + Path.DirectorySeparatorChar;
            if (IsIgnored(instanceFolder))
                continue;

            yield return instanceFolder;
        }
    }

    /// <summary>首次加载时清理残留的 .pclignore，而非跳过。</summary>
    private static bool IsIgnored(string instanceFolder)
    {
        var ignoreFilePath = $"{instanceFolder}.pclignore";
        if (!File.Exists(ignoreFilePath))
            return false;

        if (!_isFirstMcInstanceListLoad)
        {
            LauncherCommon.Log($"[Minecraft] 跳过要求忽略的项目：{instanceFolder}");
            return true;
        }

        LauncherCommon.Log($"[Minecraft] 清理残留的忽略项目：{instanceFolder}");
        try
        {
            File.Delete(ignoreFilePath);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Folder.Error.Cleanup", instanceFolder),
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Select.Folder.Error.Cleanup", instanceFolder));
        }

        return false;
    }

    /// <summary>按发布时间、加载器与名称排序，错误的实例在后，再按 <see cref="CardRank" /> 分段。</summary>
    private static List<McInstance> OrderForDisplay(IReadOnlyList<McInstance> instances) =>
    [
        .. instances
            .Where(instance => instance.state != McInstanceState.Error)
            .OrderByDescending(instance =>
                instance.releaseTime.Year >= 2000 ? instance.releaseTime : DateTime.MinValue)
            .ThenByDescending(instance => instance.Info.HasFabric)
            .ThenByDescending(instance => instance.Info.HasQuilt)
            .ThenByDescending(instance => instance.Info.HasLegacyFabric)
            .ThenByDescending(instance => instance.Info.HasNeoForge)
            .ThenByDescending(instance => instance.Info.HasForge)
            .ThenByDescending(instance => instance.Info.HasCleanroom)
            .ThenByDescending(instance => instance.Info.HasLabyMod)
            .ThenByDescending(instance => instance.Info.HasOptiFine)
            .ThenByDescending(instance => instance.Info.HasLiteLoader)
            .ThenByDescending(instance =>
            {
                var info = instance.Info;
                var code = info.ForgelikeCode;
                return code > 0 ? code : info.HasOptiFine ? info.OptiFineCode : 0;
            })
            .ThenByDescending(instance => instance.Name, StringComparer.Ordinal)
            .Concat(instances.Where(instance => instance.state == McInstanceState.Error))
            .OrderBy(CardRank)
    ];

    /// <summary>收藏在前、隐藏在后，使自动选择跳过隐藏实例。</summary>
    private static int CardRank(McInstance instance) =>
        StatesInstanceCategoryStore.ReadPlacement(instance.PathInstance) == InstancePlacement.Hidden ? 2
        : StatesInstanceCategoryStore.ReadFavorite(instance.PathInstance) ? 0
        : 1;
}
