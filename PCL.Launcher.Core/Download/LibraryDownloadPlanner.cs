using PCL.Core.App;
using PCL.Core.IO;
using PCL.Network;

namespace PCL;

/// <summary>把 PCL.Core 的支持库文件计划转换为安装器使用的下载任务。</summary>
public static class LibraryDownloadPlanner
{
    public static List<LibraryPlan> PlanFromJson(
        JsonObject json,
        string runFolder)
    {
        return
        [
            .. new LibraryFilePlanner(
                json,
                Path.Combine(runFolder, "libraries"),
                runFolder).Create()
        ];
    }

    public static string GetPath(string mavenId, string? customMcFolder = null)
    {
        return MavenPathResolver.GetLibraryPath(
            Path.Combine(customMcFolder ?? GameFolders.mcFolderSelected ?? "", "libraries"),
            mavenId);
    }

    public static List<DownloadFile> BuildInstanceFiles(MinecraftInstance instance)
    {
        if (!instance.IsLoaded) instance.Load();
        var result = new List<DownloadFile>();

        try
        {
            if (GameDownload.DlClientJarGet(instance, true) is { } jar)
                result.Add(jar);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "实例缺失主 Jar 文件所必须的信息", LauncherLogLevel.Developer);
        }

        result.AddRange(
            BuildLibraryFiles(new LibraryFilePlanner(instance).Create(), instance.GameDirectory));

        InstallerArtifactPlanner.Add(instance, result);

        if (InstallerArtifactPlanner.ShouldIgnoreFileCheck(instance))
            result = [.. result.Where(file => !File.Exists(file.LocalPath))];

        return result.Distinct((a, b) => a.LocalPath == b.LocalPath);
    }

    public static List<DownloadFile> BuildLibraryFiles(
        IReadOnlyList<LibraryPlan> plans,
        string? minecraftFolder = null)
    {
        var result = new List<DownloadFile>();
        foreach (var plan in plans)
        {
            var checker = new FileChecker(
                actualSize: plan.Expectation.ActualSize,
                hash: plan.Expectation.Hash);
            if (checker.Check(plan.LocalPath) is null)
                continue;
            if (plan.IsLocal)
                continue;

            if (plan.LocalPath.Contains("transformer-discovery-service"))
            {
                ReleaseTransformerDiscoveryService(plan);
                continue;
            }

            var urls = plan.Urls.ToList();
            if (urls.Count == 0 && !string.IsNullOrEmpty(minecraftFolder))
            {
                var librariesRoot = Path.Combine(minecraftFolder, "libraries");
                var relative = Path
                    .GetRelativePath(librariesRoot, plan.LocalPath)
                    .Replace(Path.DirectorySeparatorChar, '/');
                urls.Add($"https://libraries.minecraft.net/{relative}");
                if (!GameDownload.DlSourcePreferMojang)
                    urls.Insert(0, $"https://bmclapi2.bangbang93.com/maven/{relative}");
            }

            if (urls.Count == 0)
                continue;

            if (plan.LocalPath.Contains(
                    $"optifine{Path.DirectorySeparatorChar}OptiFine"))
            {
                _AddOptiFineMirrorUrl(urls, plan, minecraftFolder ?? "");
            }
            else if (plan.Name.Contains("LabyMod", StringComparison.Ordinal))
            {
                if (plan.Urls.Count > 0) urls.AddRange(plan.Urls);
                checker = new FileChecker(hash: plan.Expectation.Hash);
            }

            result.Add(new DownloadFile(urls.Distinct(), plan.LocalPath, checker));
        }

        return result.Distinct((a, b) => a.LocalPath == b.LocalPath);
    }

    private static void ReleaseTransformerDiscoveryService(LibraryPlan plan)
    {
        if (File.Exists(plan.LocalPath))
            return;

        using var stream = Basics.GetResourceStream("Resources/transformer.jar");
        if (stream is not null)
            Files.WriteAllStream(plan.LocalPath, stream);
    }

    private static void _AddOptiFineMirrorUrl(
        List<string> urls,
        LibraryPlan plan,
        string minecraftFolder)
    {
        if (string.IsNullOrEmpty(minecraftFolder))
            return;

        var folder =
            Path.Combine(minecraftFolder, "libraries", "optifine", "OptiFine")
            + Path.DirectorySeparatorChar;
        var basePart =
            $"{plan.LocalPath.Replace(folder, "").Split('_')[0]}/"
            + Path.GetFileName(plan.LocalPath).Replace("-", "_");
        var path = $"/maven/com/optifine/{basePart}";

        if (path.Contains("_pre", StringComparison.OrdinalIgnoreCase))
            path = path.Replace("com/optifine/", "com/optifine/preview_");
        urls.Add($"https://bmclapi2.bangbang93.com{path}");
    }
}