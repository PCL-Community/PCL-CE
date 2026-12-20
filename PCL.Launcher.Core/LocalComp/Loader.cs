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

    public static LocalCompMetadataCoordinator MetadataCoordinator { get; } = new();

    private static void CompResourceListLoad(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader)
    {
        var data = loader.input
            ?? throw new InvalidOperationException("资源列表加载器输入为空");
        var session = MetadataCoordinator.Begin(data.frm, data.gameVersion.PathInstance, loader.AbortedToken);
        data.MetadataSession = session;
        data.MetadataTask = Task.CompletedTask;
        data.MetadataPending = [];
        data.MetadataArchivePaths = [];
        data.MetadataStamps.Clear();
        data.MetadataBackground = false;
        data.MetadataScanComplete = false;
        var metadataLaunched = false;

        try
        {
            CompLocalUi.Current?.SetLoadProgress(data.frm, false);

            if (!WaitForResourceUpdate(loader, data))
                return;

            var modList = LoadResourceListFiles(data, out var scanComplete);
            UpdateResourceListProgress(loader, data, modList.Count);

            var cache = LoadLocalModInfoCache();
            var modUpdateList = new List<LocalCompFile>();

            if (!LoadModInfoForResourceList(
                    loader,
                    data,
                    modList,
                    cache,
                    modUpdateList,
                    scanComplete))
                return;

            loader.Progress = 0.99d;
            LauncherCommon.Log(
                $"[Mod] 共有 {modList.Count} 个 Mod，"
                + $"其中 {modUpdateList.Count(mod => mod.Comp is null)} 个需要联网获取信息，"
                + $"{modUpdateList.Count(mod => mod.Comp is not null)} 个需要更新信息");

            modList.Sort(CompareLocalCompFiles);

            metadataLaunched = CompleteResourceListLoad(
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
        finally
        {
            if (!metadataLaunched)
                session.Dispose();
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

    private static List<LocalCompFile> LoadResourceListFiles(CompLocalLoaderData data, out bool scanComplete)
    {
        scanComplete = false;
        var modList = new List<LocalCompFile>();
        if (!Directory.Exists(data.compPath))
            return modList;

        if (data.compType == CompType.Schematic)
            EnumerateSchematicResourceFiles(data, modList);
        else
            scanComplete = EnumerateRegularResourceFiles(data, modList);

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

    private static bool EnumerateRegularResourceFiles(
        CompLocalLoaderData data,
        List<LocalCompFile> modList)
    {
        var complete = true;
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
                    complete = false;
                    LauncherCommon.Log(ex, $"处理文件失败：{file.FullName}");
                }
        }
        catch (Exception ex)
        {
            complete = false;
            LauncherCommon.Log(ex, $"枚举文件夹失败：{data.compPath}");
        }
        return complete;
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
        List<LocalCompFile> modUpdateList,
        bool scanComplete)
    {
        if (data.compType != CompType.Schematic)
        {
            var archiveEntries = modList
                .Where(static entry => !entry.IsFolder)
                .ToList();

            if (archiveEntries.Count > 0 || scanComplete)
            {
                var background = data.compType == CompType.Mod && data.frm is ICompLocalPage && CompLocalUi.Current is not null;
                var fullParser = BudgetedJarParser.ForInstance(data.gameVersion.PathInstance);
                data.MetadataBackground = background;
                data.MetadataScanComplete = scanComplete;
                data.MetadataArchivePaths = archiveEntries.Select(entry => entry.path).ToArray();
                var pending = new List<LocalCompFile>();
                foreach (var entry in archiveEntries)
                    data.MetadataStamps[entry.path] = LocalCompFileStamp.Capture(entry.path);
                foreach (var entry in archiveEntries)
                {
                    if (background && fullParser.TryGetCached(entry.path, out var cached, loader.AbortedToken))
                        entry.ApplyParseResult(new JarParseResult(entry.path, cached, null), data.loaders);
                    else
                        pending.Add(entry);
                }
                var mode = data.compType == CompType.Mod && !background ? JarParsingMode.Full : JarParsingMode.Shallow;
                var parser = BudgetedJarParser.ForInstance(data.gameVersion.PathInstance, mode);
                var parseResults = parser
                    .ParseManyAsync(pending.Select(static entry => entry.path), cancellationToken: loader.AbortedToken,
                        completedScanDirectory: scanComplete && !background ? data.compPath : null,
                        completedScanRecursive: data.compType != CompType.DataPack)
                    .GetAwaiter()
                    .GetResult();

                for (var i = 0; i < pending.Count; i++)
                    pending[i].ApplyParseResult(parseResults[i], data.loaders, mode == JarParsingMode.Full);
                if (background)
                {
                    data.MetadataPending = pending.Where(entry => entry.IsFileAvailable).ToArray();
                    foreach (var entry in data.MetadataPending)
                    {
                        entry.MetadataCancellation = data.MetadataSession!.Token;
                        entry.IsMetadataPending = true;
                    }
                }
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

    private static bool CompleteResourceListLoad(
        LoaderTask<CompLocalLoaderData, List<LocalCompFile>> loader,
        CompLocalLoaderData data,
        List<LocalCompFile> modList,
        List<LocalCompFile> modUpdateList,
        JsonObject cache)
    {
        if (loader.IsAborted)
            return false;

        loader.output = modList;
        if (data.MetadataBackground)
            data.MetadataTask = CompleteMetadataAsync(data);

        if (modUpdateList.Count != 0)
        {
            data.detailInfo = new KeyValuePair<List<LocalCompFile>, JsonObject>(modUpdateList, cache);
            CompUpdateDetailLoader.Start(loader.input, true);
        }
        return data.MetadataBackground;
    }

    private static Task CompleteMetadataAsync(CompLocalLoaderData data)
    {
        var session = data.MetadataSession!;
        var pending = data.MetadataPending.Select(entry =>
            (Entry: entry, Stamp: data.MetadataStamps.GetValueOrDefault(entry.path))).ToArray();
        var preferredLoaders = data.loaders.ToArray();
        var archivePaths = data.MetadataArchivePaths.ToArray();
        var scanDirectory = data.MetadataScanComplete ? data.compPath : null;
        var recursive = data.compType != CompType.DataPack;
        var page = data.frm;
        var instancePath = session.InstancePath;
        return Task.Run(async () =>
        {
            try
            {
                var candidates = pending.Where(item => item.Stamp is not null).ToArray();
                var parser = BudgetedJarParser.ForInstance(session.InstancePath);
                var results = await parser.ParseManyAsync(archivePaths,
                    cancellationToken: session.Token,
                    completedScanDirectory: scanDirectory,
                    completedScanRecursive: recursive).ConfigureAwait(false);
                var resultByPath = archivePaths.Select((path, index) => (path, Result: results[index]))
                    .ToDictionary(item => item.path, item => item.Result, StringComparer.Ordinal);
                var snapshots = candidates.Select(item =>
                {
                    var snapshot = new LocalCompFile(item.Stamp!.Value.Path);
                    snapshot.ApplyParseResult(resultByPath[item.Stamp.Value.Path], preferredLoaders);
                    return (item.Entry, Stamp: item.Stamp.Value, Snapshot: snapshot);
                }).ToArray();
                session.Token.ThrowIfCancellationRequested();
                var ui = CompLocalUi.Current;
                if (ui is not null)
                    await ui.ApplyMetadataAsync(data, () => session.TryApply(page, instancePath, () =>
                    {
                        foreach (var item in snapshots)
                            item.Entry.TryApplyMetadataSnapshot(item.Snapshot, item.Stamp);
                    })).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (session.Token.IsCancellationRequested) { }
            catch (Exception error)
            {
                LauncherCommon.Log(error, "补全本地模组元数据失败");
            }
            finally
            {
                session.Dispose();
            }
        });
    }

    public class CompLocalLoaderData
    {
        public LocalCompMetadataCoordinator.Session? MetadataSession { get; internal set; }
        internal LocalCompFile[] MetadataPending = [];
        internal string[] MetadataArchivePaths = [];
        internal bool MetadataBackground;
        internal bool MetadataScanComplete;
        internal Dictionary<string, LocalCompFileStamp?> MetadataStamps = new(StringComparer.Ordinal);
        public Task MetadataTask { get; internal set; } = Task.CompletedTask;
        public string compPath = "";
        public CompType compType;

        public KeyValuePair<List<LocalCompFile>, JsonObject> detailInfo;
        public object? frm;
        public McInstance gameVersion = null!;
        public List<CompLoaderType> loaders = [];
    }
}
