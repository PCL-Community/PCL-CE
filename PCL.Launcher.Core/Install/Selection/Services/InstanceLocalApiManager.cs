namespace PCL.Install.Selection;

/// <summary>执行实例本地 API 识别、匹配与被替换文件清理，将文件 I/O 职责从视图层剥离。</summary>
public sealed class InstanceLocalApiManager : IInstanceLocalApiManager
{
    public ExistingInstanceApiSnapshot Scan(
        MinecraftInstance instance,
        List<Comp.CompFile>? fabricApiCatalog,
        List<Comp.CompFile>? legacyFabricApiCatalog,
        List<Comp.CompFile>? optiFabricCatalog)
    {
        var fabricLocal = TryGetLocalComp(instance, ["fabric-api", "fabric"], "fabric", "api");
        var legacyLocal = TryGetLocalComp(
            instance,
            ["legacy-fabric-api", "legacy-fabric"],
            "legacy-fabric",
            "api");
        var optiFabricLocal = TryGetLocalComp(instance, ["optifabric"], "optifabric", "opti");

        return new ExistingInstanceApiSnapshot
        {
            FabricApiLocal = fabricLocal,
            LegacyFabricApiLocal = legacyLocal,
            OptiFabricLocal = optiFabricLocal,
            FabricApiMatched = MatchByHash(fabricLocal, fabricApiCatalog),
            LegacyFabricApiMatched = MatchByHash(legacyLocal, legacyFabricApiCatalog),
            OptiFabricMatched = MatchByHash(optiFabricLocal, optiFabricCatalog)
        };
    }

    public bool ApplyMatchedApis(
        MinecraftInstance instance,
        ExistingInstanceApiSnapshot snapshot,
        InstallLoaderSelection selection,
        List<Comp.CompFile>? fabricApiCatalog,
        List<Comp.CompFile>? legacyFabricApiCatalog,
        List<Comp.CompFile>? optiFabricCatalog)
    {
        var info = instance.Info;
        var changed = false;

        if (info.HasFabric && selection.FabricVersion is not null)
        {
            snapshot.FabricApiMatched ??= MatchByHash(snapshot.FabricApiLocal, fabricApiCatalog);
            if (snapshot.FabricApiMatched is not null && selection.FabricApi is null)
            {
                selection.FabricApi = snapshot.FabricApiMatched;
                changed = true;
            }
        }

        if (info.HasLegacyFabric && selection.LegacyFabricVersion is not null)
        {
            snapshot.LegacyFabricApiMatched ??=
                MatchByHash(snapshot.LegacyFabricApiLocal, legacyFabricApiCatalog);
            if (snapshot.LegacyFabricApiMatched is not null && selection.LegacyFabricApi is null)
            {
                selection.LegacyFabricApi = snapshot.LegacyFabricApiMatched;
                changed = true;
            }
        }

        if (info is { HasFabric: true, HasOptiFine: true } && selection.FabricVersion is not null)
        {
            snapshot.OptiFabricMatched ??=
                MatchByHash(snapshot.OptiFabricLocal, optiFabricCatalog);
            if (snapshot.OptiFabricMatched is not null && selection.OptiFabric is null)
            {
                selection.OptiFabric = snapshot.OptiFabricMatched;
                changed = true;
            }
        }

        return changed;
    }

    public void StripUnchangedApiDownloads(
        McInstallRequest request,
        InstallLoaderSelection selection,
        ExistingInstanceApiSnapshot snapshot)
    {
        if (IsSameApi(selection.FabricApi, snapshot.FabricApiMatched, snapshot.FabricApiPath))
            request.fabricApi = null;
        if (IsSameApi(
                selection.LegacyFabricApi,
                snapshot.LegacyFabricApiMatched,
                snapshot.LegacyFabricApiPath))
            request.legacyFabricApi = null;
        if (IsSameApi(selection.OptiFabric, snapshot.OptiFabricMatched, snapshot.OptiFabricPath))
            request.optiFabric = null;
    }

    public void DeleteReplacedApiFiles(
        InstallLoaderSelection selection,
        ExistingInstanceApiSnapshot snapshot)
    {
        DeleteIfReplaced(snapshot.FabricApiPath, snapshot.FabricApiMatched, selection.FabricApi);
        DeleteIfReplaced(
            snapshot.LegacyFabricApiPath,
            snapshot.LegacyFabricApiMatched,
            selection.LegacyFabricApi);
        DeleteIfReplaced(snapshot.OptiFabricPath, snapshot.OptiFabricMatched, selection.OptiFabric);
    }

    public void DeleteNonIsolatedLabyModFolder(MinecraftInstance instance)
    {
        if (!instance.Info.HasLabyMod
            || string.Equals(
                instance.WorkingDirectory,
                instance.Directory,
                StringComparison.OrdinalIgnoreCase))
            return;

        var folder = Path.Combine(instance.WorkingDirectory, "labymod-neo");
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "删除非隔离实例的 LabyMod 目录失败");
        }
    }

    private static LocalComp.LocalCompFile? TryGetLocalComp(
        MinecraftInstance instance,
        string[] modIds,
        string mainKeyword,
        params string[] keywords)
    {
        try
        {
            return LocalComp.GetModLocalCompByKeywords(instance, modIds, mainKeyword, keywords);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "识别实例本地 API 文件失败");
            return null;
        }
    }

    private static Comp.CompFile? MatchByHash(
        LocalComp.LocalCompFile? local,
        List<Comp.CompFile>? catalog)
    {
        if (local is null || catalog is null || catalog.Count == 0)
            return null;
        try
        {
            var hash = local.ModrinthHash;
            if (string.IsNullOrEmpty(hash))
                return null;
            return catalog.FirstOrDefault(comp => string.Equals(
                comp.Hash,
                hash,
                StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "匹配实例本地 API 文件失败");
            return null;
        }
    }

    private static void DeleteIfReplaced(
        string? path,
        Comp.CompFile? current,
        Comp.CompFile? selected)
    {
        if (string.IsNullOrEmpty(path) || selected is null)
            return;
        if (IsSameApi(selected, current, path))
            return;
        try
        {
            if (!File.Exists(path))
                return;
            File.Delete(path);
            LauncherCommon.Log($"[Install] 已删除被替换的旧 API 文件：{path}");
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"删除旧 API 文件失败：{path}");
        }
    }

    internal static bool IsSameApi(
        Comp.CompFile? selected,
        Comp.CompFile? current,
        string? currentPath)
    {
        if (selected is null)
            return false;
        if (current is not null
            && (string.Equals(selected.Hash, current.Hash, StringComparison.OrdinalIgnoreCase)
                || string.Equals(selected.Id, current.Id, StringComparison.Ordinal)))
            return true;
        return !string.IsNullOrEmpty(currentPath)
            && string.Equals(
                selected.FileName,
                Path.GetFileName(currentPath),
                StringComparison.OrdinalIgnoreCase);
    }
}
