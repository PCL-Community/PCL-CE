using McModInfo.Parser;
using PCL.Core.IO;
using PCL.Core.Utils;
using static PCL.Comp;
using static PCL.Loading;

namespace PCL;

public static partial class LocalComp
{
    public static readonly LoaderTask<CompLocalLoaderData, List<LocalCompFile>>
        CompResourceListLoader =
            new("Comp Resource List Loader", CompResourceListLoad);

    private static void CompResourceListLoad(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader)
    {
        var data = loader.input
            ?? throw new InvalidOperationException("资源列表加载器输入为空");

        try
        {
            CompLocalUi.Current?.SetLoadProgress(data.frm, false);

            if (!WaitForResourceUpdate(loader, data))
                return;

            var modList = LoadResourceListFiles(data);
            UpdateResourceListProgress(loader, data, modList.Count);

            var cache = LoadLocalModInfoCache();
            var modUpdateList = new List<LocalCompFile>();

            if (!LoadModInfoForResourceList(
                    loader,
                    data,
                    modList,
                    cache,
                    modUpdateList))
                return;

            loader.Progress = 0.99d;
            LauncherCommon.Log(
                $"[Mod] 共有 {modList.Count} 个 Mod，"
                + $"其中 {modUpdateList.Count(mod => mod.Comp is null)} 个需要联网获取信息，"
                + $"{modUpdateList.Count(mod => mod.Comp is not null)} 个需要更新信息");

            modList.Sort(CompareLocalCompFiles);

            CompleteResourceListLoad(
                loader,
                data,
                modList,
                modUpdateList,
                cache);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "Mod 列表加载失败");
            throw;
        }
    }

    private static bool WaitForResourceUpdate(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader,
        CompLocalLoaderData data)
    {
        if (!CompLocalUi.Current?.IsUpdating(data.compPath) == true)
            return true;

        LauncherCommon.Log($"[Mod] 等待资源更新完成后才能继续加载资源列表：{data.compPath}");

        try
        {
            CompLocalUi.Current?.SetLoadText(data.frm, "Instance.Resource.Update.WaitingForUpdate");

            while (CompLocalUi.Current?.IsUpdating(data.compPath) == true)
            {
                if (loader.IsAborted)
                    return false;

                Thread.Sleep(100);
            }
        }
        finally
        {
            CompLocalUi.Current?.SetLoadText(data.frm, "Instance.Resource.List.Loading");
        }

        CompLocalUi.Current?.UpdateOnly(data.frm);
        return true;
    }

    private static List<LocalCompFile> LoadResourceListFiles(CompLocalLoaderData data)
    {
        var modList = new List<LocalCompFile>();
        if (!Directory.Exists(data.compPath))
            return modList;

        if (data.compType == CompType.Schematic)
            EnumerateSchematicResourceFiles(data, modList);
        else
            EnumerateRegularResourceFiles(data, modList);

        return modList;
    }

    private static void EnumerateSchematicResourceFiles(
        CompLocalLoaderData data,
        List<LocalCompFile> modList)
    {
        var currentFolderPath = CompLocalUi.Current?.GetCurrentFolderPath(data.frm) ?? "";
        var searchPath = string.IsNullOrEmpty(currentFolderPath)
            ? data.compPath
            : currentFolderPath;

        try
        {
            var directoryInfo = new DirectoryInfo(searchPath);
            modList.AddRange(
                directoryInfo
                    .EnumerateDirectories("*", SearchOption.AllDirectories)
                    .Select(directory =>
                        new LocalCompFile(Path.Combine(directory.FullName, "__FOLDER__"))));

            foreach (var file in directoryInfo.EnumerateFiles("*", SearchOption.AllDirectories))
                try
                {
                    if (LocalCompFile.IsCompFile(file.FullName, data.compType))
                        modList.Add(new LocalCompFile(file.FullName));
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(ex, $"处理文件失败：{file.FullName}");
                }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"枚举文件失败：{searchPath}");
        }
    }

    private static void EnumerateRegularResourceFiles(
        CompLocalLoaderData data,
        List<LocalCompFile> modList)
    {
        try
        {
            var directoryDepth = data.compType == CompType.DataPack
                ? SearchOption.TopDirectoryOnly
                : SearchOption.AllDirectories;
            modList.AddRange(
                new DirectoryInfo(data.compPath)
                    .EnumerateDirectories("*", directoryDepth)
                    .Select(directory =>
                        new LocalCompFile(Path.Combine(directory.FullName, "__FOLDER__"))));

            var files = data.compType == CompType.DataPack
                ? new DirectoryInfo(data.compPath).EnumerateFiles(
                    "*",
                    SearchOption.TopDirectoryOnly)
                : Files.EnumerateFiles(data.compPath);
            foreach (var file in files)
                try
                {
                    if (LocalCompFile.IsCompFile(file.FullName, data.compType))
                        modList.Add(new LocalCompFile(file.FullName));
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(ex, $"处理文件失败：{file.FullName}");
                }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"枚举文件夹失败：{data.compPath}");
        }
    }

    private static void UpdateResourceListProgress(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader,
        CompLocalLoaderData data,
        int modCount)
    {
        loader.Progress = 0.05d;
        if (modCount > 50)
            CompLocalUi.Current?.SetLoadProgress(data.frm, true);
    }

    private static JsonObject LoadLocalModInfoCache()
    {
        var cachePath = Path.Combine(LauncherPaths.Temp, "Cache", "LocalComp.json");
        var cache = new JsonObject();

        try
        {
            var cacheContent = Files.ReadAllTextOrEmpty(cachePath);
            if (!string.IsNullOrWhiteSpace(cacheContent))
            {
                cache = (JsonObject)LauncherCommon.GetJson(cacheContent);
                if (!cache.ContainsKey("version")
                    || cache["version"].ToObject<int>() != LocalModCacheVersion)
                {
                    LauncherCommon.Log(
                        "[Mod] 本地 Mod 信息缓存版本已过期，将弃用这些缓存信息",
                        LauncherLogLevel.Debug);
                    cache = new JsonObject();
                }
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "读取本地 Mod 信息缓存失败，已重置");
            cache = new JsonObject();
        }

        cache["version"] = LocalModCacheVersion;
        return cache;
    }

    private static bool LoadModInfoForResourceList(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader,
        CompLocalLoaderData data,
        List<LocalCompFile> modList,
        JsonObject cache,
        List<LocalCompFile> modUpdateList)
    {
        if (modList.Count == 0)
            return true;

        if (data.compType != CompType.Schematic)
        {
            var archiveEntries = modList
                .Where(static entry => !entry.IsFolder && File.Exists(entry.path))
                .ToList();

            if (archiveEntries.Count > 0)
            {
                var parser = data.compType == CompType.Mod
                    ? LocalModParser.FullParser
                    : LocalModParser.ShallowParser;
                var parseResults = parser
                    .ParseManyAsync(archiveEntries.Select(static entry => entry.path))
                    .GetAwaiter()
                    .GetResult();

                for (var i = 0; i < archiveEntries.Count; i++)
                    archiveEntries[i].ApplyParseResult(parseResults[i], data.loaders);
            }
        }

        foreach (var modEntry in modList)
        {
            loader.Progress += 0.94d / modList.Count;
            if (loader.IsAborted)
                return false;

            if (modEntry.IsFolder)
                continue;

            if (data.compType == CompType.Schematic)
                modEntry.LoadBasicInfo();
            else
                modEntry.Load(data.loaders);

            if (modEntry.State == LocalCompFile.LocalFileStatus.Unavailable)
                continue;

            var cacheKey = modEntry.ModrinthHash
                + data.gameVersion.Info.VanillaName
                + data.loaders.Join("");

            if (cache[cacheKey] is JsonObject cachedJson)
            {
                modEntry.FromJson(cachedJson);
                if (modEntry.Comp?.LogoUrl is null)
                    modEntry.EnsureLocalLogoExtracted();

                var cacheTime = cachedJson["Comp"]?["CacheTime"];

                if (modEntry.CompLoaded
                    && cacheTime is not null
                    && DateTime.Now - cacheTime.ToObject<DateTime>() < new TimeSpan(6, 0, 0))
                    continue;
            }

            if (modEntry.Comp?.LogoUrl is null)
                modEntry.EnsureLocalLogoExtracted();

            modUpdateList.Add(modEntry);
        }

        return true;
    }

    private static int CompareLocalCompFiles(LocalCompFile left, LocalCompFile right)
    {
        var leftUnavailable = left.State == LocalCompFile.LocalFileStatus.Unavailable;
        var rightUnavailable = right.State == LocalCompFile.LocalFileStatus.Unavailable;

        if (leftUnavailable != rightUnavailable)
            return leftUnavailable ? 1 : -1;

        return string.Compare(right.FileName, left.FileName, StringComparison.Ordinal);
    }

    private static void CompleteResourceListLoad(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader,
        CompLocalLoaderData data,
        List<LocalCompFile> modList,
        List<LocalCompFile> modUpdateList,
        JsonObject cache)
    {
        if (loader.IsAborted)
            return;

        loader.output = modList;

        if (modUpdateList.Count == 0)
            return;

        data.detailInfo = new KeyValuePair<List<LocalCompFile>, JsonObject>(modUpdateList, cache);
        CompUpdateDetailLoader.Start(loader.input, true);
    }

    public class CompLocalLoaderData
    {
        public string compPath = "";
        public CompType compType;

        public KeyValuePair<List<LocalCompFile>, JsonObject> detailInfo;
        public object? frm;
        public McInstance gameVersion = null!;
        public List<CompLoaderType> loaders = [];
    }
}