using System.IO.Enumeration;
using System.Text;
using PCL.Core.IO;
using PCL.Core.Minecraft.ModParser;
using PCL.Core.Utils;
using PCL.Core.Utils.Codecs;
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
            data.UpdatePage(page => page.LoadProgressVisible = false);

            if (!WaitForResourceUpdate(loader, data))
                return;

            var modList = LoadResourceListFiles(data);
            UpdateResourceListProgress(loader, data, modList.Count);

            var cache = modList.Exists(file => !file.IsFolder)
                ? LoadLocalModInfoCache()
                : new JsonObject();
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
        if (!CompLocalUpdateRegistry.IsUpdating(data.compPath))
            return true;

        LauncherCommon.Log($"[Mod] 等待资源更新完成后才能继续加载资源列表：{data.compPath}");

        try
        {
            data.UpdatePage(page => page.SetLoadText("Instance.Resource.Update.WaitingForUpdate"));

            while (CompLocalUpdateRegistry.IsUpdating(data.compPath))
            {
                if (loader.IsAborted)
                    return false;

                Thread.Sleep(100);
            }
        }
        finally
        {
            data.UpdatePage(page => page.SetLoadText("Instance.Resource.List.Loading"));
        }

        data.UpdatePage(_ => LoaderFolderRun(
            loader,
            data.SearchPath,
            LoaderFolderRunType.UpdateOnly));
        return true;
    }

    internal static List<LocalCompFile> LoadResourceListFiles(CompLocalLoaderData data)
    {
        var modList = new List<LocalCompFile>();
        if (!Directory.Exists(data.compPath))
            return modList;

        var searchPath = data.compType == CompType.Schematic ? data.SearchPath : data.compPath;
        try
        {
            if (data.compType == CompType.DataPack)
            {
                modList.AddRange(EnumerateDatapacks(searchPath));
                return modList;
            }

            foreach (var item in EnumerateResourceEntries(searchPath))
                try
                {
                    if (item.IsDirectory)
                        modList.Add(new LocalCompFile(Path.Combine(item.FullName, "__FOLDER__")));
                    else if (LocalCompFile.IsCompFile(item.FullName, data.compType))
                        modList.Add(new LocalCompFile(item.FullName));
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(ex, $"处理文件失败：{item.FullName}");
                }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"枚举文件夹失败：{searchPath}");
        }

        return modList;
    }

    internal static IEnumerable<(string FullName, bool IsDirectory)> EnumerateResourceEntries(
        string path)
    {
        var items = new FileSystemEnumerable<(string FullName, bool IsDirectory)>(
            Path.GetFullPath(path),
            static (ref entry) => (entry.ToFullPath(), entry.IsDirectory),
            new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = 0,
                IgnoreInaccessible = false
            })
        {
            ShouldIncludePredicate = static (ref entry) =>
                !entry.IsDirectory
                || !LocalCompFileOperations.ReplacementBatch.IsBackupFolder(entry.FileName)
        };
        items.ShouldRecursePredicate = items.ShouldIncludePredicate;
        return items;
    }

    internal static IEnumerable<LocalCompFile> EnumerateDatapacks(string path)
    {
        return Directory
            .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
            .Where(file => LocalCompFile.IsCompFile(file, CompType.DataPack))
            .Select(file => new LocalCompFile(file));
    }

    private static void UpdateResourceListProgress(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader,
        CompLocalLoaderData data,
        int modCount)
    {
        loader.Progress = 0.05d;
        if (modCount > 50)
            data.UpdatePage(page => page.LoadProgressVisible = true);
    }

    private static JsonObject LoadLocalModInfoCache()
    {
        var cachePath = Path.Combine(LauncherPaths.Temp, "Cache", "LocalComp.json");
        var cache = new JsonObject();

        try
        {
            var bytes = Files.ReadAllBytesOrEmpty(cachePath);
            if (bytes.Length > 0)
            {
                var encoding = EncodingDetector.DetectEncoding(bytes);
                var content = bytes.AsSpan();
                if (content.StartsWith(encoding.Preamble))
                    content = content[encoding.Preamble.Length..];

                cache = encoding.CodePage == Encoding.UTF8.CodePage
                    ? JsonNode.Parse(content, JsonCompat.NodeOptions, JsonCompat.DocumentOptions)!
                        .AsObject()
                    : LauncherCommon.GetJson(encoding.GetString(content)).AsObject();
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
        var preferredLoaders = GetPreferredParseLoaders(data);

        if (data.compType != CompType.Schematic)
        {
            var archiveEntries = modList
                .Where(static entry => !entry.IsFolder)
                .ToList();

            if (archiveEntries.Count > 0)
            {
                var parser = data.compType == CompType.Mod
                    ? LocalModParser.FullParser
                    : LocalModParser.ShallowParser;
                var parseResults = parser
                    .ParseManyAsync(
                        archiveEntries.Select(static entry => entry.path),
                        cancellationToken: loader.AbortedToken)
                    .GetAwaiter()
                    .GetResult();

                for (var i = 0; i < archiveEntries.Count; i++)
                    archiveEntries[i].ApplyParseResult(parseResults[i], preferredLoaders);
            }
        }

        List<LocalCompFile>? iconExtractionTargets = null;

        string? cacheSuffix = null;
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
                modEntry.Load(preferredLoaders);

            if (modEntry.State == LocalCompFile.LocalFileStatus.Unavailable)
                continue;

            cacheSuffix ??= data.gameVersion.Info.VanillaName + data.loaders.Join("");
            var cacheKey = modEntry.ModrinthHash + cacheSuffix;

            if (cache[cacheKey] is JsonObject cachedJson)
            {
                modEntry.FromJson(cachedJson);
                if (modEntry.NeedsLocalLogo)
                    (iconExtractionTargets ??= []).Add(modEntry);

                var cacheTime = cachedJson["Comp"]?["CacheTime"];

                if (modEntry.CompLoaded
                    && cacheTime is not null
                    && DateTime.Now - cacheTime.ToObject<DateTime>() < new TimeSpan(6, 0, 0))
                    continue;
            }
            else if (modEntry.NeedsLocalLogo)
            {
                (iconExtractionTargets ??= []).Add(modEntry);
            }

            modUpdateList.Add(modEntry);
        }

        if (iconExtractionTargets is { Count: > 0 })
            try
            {
                Parallel.ForEach(
                    iconExtractionTargets,
                    new ParallelOptions
                    {
                        CancellationToken = loader.AbortedToken
                    },
                    static entry => entry.EnsureLocalLogoExtracted());
            }
            catch (OperationCanceledException) when (loader.IsAborted)
            {
                return false;
            }

        return true;
    }

    private static IReadOnlyList<CompLoaderType> GetPreferredParseLoaders(CompLocalLoaderData data)
    {
        // Quilt 实例的 data.loaders 为兼顾在线检索把 Fabric 排在前面，本地元数据解析仍应优先精确匹配 Quilt。
        if (data.gameVersion?.Info.HasQuilt == true
            && !data.gameVersion.Info.HasFabric
            && data.loaders.Contains(CompLoaderType.Quilt))
        {
            var ordered = new List<CompLoaderType>(data.loaders.Count)
            {
                CompLoaderType.Quilt
            };
            foreach (var loader in data.loaders)
                if (loader != CompLoaderType.Quilt)
                    ordered.Add(loader);

            return ordered;
        }

        return data.loaders;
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

        if (modUpdateList.Count != 0)
        {
            data.detailInfo =
                new KeyValuePair<List<LocalCompFile>, JsonObject>(modUpdateList, cache);
            CompUpdateDetailLoader.Start(data, true);
        }
    }

    public class CompLocalLoaderData
    {
        public string compPath = "";
        public CompType compType;

        public KeyValuePair<List<LocalCompFile>, JsonObject> detailInfo;
        public McInstance gameVersion = null!;
        public List<CompLoaderType> loaders = [];
        public ICompLocalPage? Page { get; init; }
        public string? CurrentFolderPath { get; init; }

        internal string SearchPath =>
            string.IsNullOrEmpty(CurrentFolderPath) ? compPath : CurrentFolderPath;

        internal void UpdatePage(Action<ICompLocalPage> update)
        {
            if (Page is not { } page) return;
            LauncherCommon.RunInUi(() =>
            {
                if (ReferenceEquals(CompResourceListLoader.input, this))
                    update(page);
            });
        }
    }
}