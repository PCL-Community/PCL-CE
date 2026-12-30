using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Utils;

namespace PCL;

public static partial class InstanceList
{
    /// <summary>是否要求本次加载强制刷新实例列表。</summary>
    public static bool mcInstanceListForceRefresh;

    /// <summary>是否为本次打开 PCL 后第一次加载实例列表。 这会清理所有 .pclignore 文件，而非跳过这些对应实例。</summary>
    private static bool _isFirstMcInstanceListLoad = true;

    /// <summary>加载 Minecraft 文件夹的实例列表。</summary>
    public static Loading.LoaderTask<string, int> mcInstanceListLoader = new(
        "Minecraft Instance List",
        InitMcInstanceList)
    {
        reloadTimeout = 1
    };

    private static void InitMcInstanceList(Loading.LoaderTask<string, int> loader)
    {
        var path = loader.input
            ?? throw new InvalidOperationException("实例列表加载器输入为空");
        try
        {
            var folderList = _GetInstanceFolders(path);
            if (folderList.Length == 0)
            {
                if (loader.IsAborted)
                    return;

                Instances = [];
                _ClearInstanceSelection(path);
                return;
            }

            var folderListCheck = _GetInstanceCacheCheck(folderList);
            var useCache = !mcInstanceListForceRefresh
                && LauncherText.Val(
                    Ini.Read(
                        Path.Combine(path, "PCL.ini"),
                        "InstanceCache"))
                == folderListCheck;

            var result = useCache ? LoadMcInstancesFromCache(folderList) : null;
            if (loader.IsAborted)
                return;
            if (result is null)
            {
                mcInstanceListForceRefresh = false;
                LauncherCommon.Log("[Minecraft] 文件夹列表变更或缓存无效，重载所有实例");
                result = LoadMcInstancesWithoutCache(folderList);
                if (loader.IsAborted)
                    return;
                Ini.Write(
                    Path.Combine(path, "PCL.ini"),
                    "InstanceCache",
                    folderListCheck.ToString());
            }

            var ordered = OrderForDisplay(result);
            if (loader.IsAborted)
                return;

            Instances = ordered;
            _isFirstMcInstanceListLoad = false;

            _SelectInstanceAfterLoad(path);

            if (Config.Debug.AddRandomDelay)
                Thread.Sleep(RandomUtils.NextInt(200, 3000));
        }
        catch (ThreadInterruptedException)
        {
        }
        catch (Exception ex)
        {
            if (loader.IsAborted)
                return;
            Ini.Write(
                Path.Combine(path, "PCL.ini"),
                "InstanceCache",
                "");
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Instance.Error.ListLoad"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Select.Instance.Error.ListLoad"));
        }
    }

    private static DirectoryInfo[] _GetInstanceFolders(string path)
    {
        var versionsPath = Path.Combine(path, "versions");
        if (!Directory.Exists(versionsPath))
            return [];

        try
        {
            return new DirectoryInfo(versionsPath).GetDirectories();
        }
        catch (Exception ex)
        {
            throw new Exception(
                Lang.Text("Minecraft.Error.CannotReadInstanceFolder", versionsPath),
                ex);
        }
    }

    private static void _ClearInstanceSelection(string path)
    {
        Ini.Write(Path.Combine(path, "PCL.ini"), "InstanceCache", "");
        McMcInstanceSelected = null;
        States.Game.SelectedInstance = "";
        LauncherCommon.Log("[Minecraft] 未找到可用 Minecraft 实例");
    }

    private static int _GetInstanceCacheCheck(DirectoryInfo[] folderList)
    {
        var folderListHash = LauncherCommon.GetHash(
            $"{McInstanceCacheVersion}#{string.Join("#", folderList.Select(folder => folder.Name))}");
        return folderListHash % (int.MaxValue - 1);
    }

    private static void _SelectInstanceAfterLoad(string path)
    {
        var savedSelection = Ini.Read(Path.Combine(path, "PCL.ini"), "Version");
        if (!string.IsNullOrEmpty(savedSelection) && _TrySelectSavedInstance(savedSelection))
            return;

        var firstInstance = Instances.FirstOrDefault(i => i.state != McInstanceState.Error);

        if (firstInstance is not null)
        {
            McMcInstanceSelected = firstInstance;
            States.Game.SelectedInstance = McMcInstanceSelected.Name;
            LauncherCommon.Log($"[Launch] 自动选择 Minecraft 实例：{McMcInstanceSelected.PathInstance}");
            return;
        }

        McMcInstanceSelected = null;
        States.Game.SelectedInstance = "";
        LauncherCommon.Log("[Minecraft] 未找到可用 Minecraft 实例");
    }

    private static bool _TrySelectSavedInstance(string savedSelection)
    {
        foreach (var instance in Instances.Where(instance =>
                     instance.Name == savedSelection && instance.state != McInstanceState.Error))
        {
            McMcInstanceSelected = instance;
            States.Game.SelectedInstance = McMcInstanceSelected.Name;
            LauncherCommon.Log(
                $"[Minecraft] 选择该文件夹储存的 Minecraft 实例：{McMcInstanceSelected.PathInstance}");
            return true;
        }

        return false;
    }
}