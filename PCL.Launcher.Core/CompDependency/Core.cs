using PCL.Core.Minecraft.ModParser;
using PCL.Core.Minecraft.ResourceProject;
using CompFile = PCL.Comp.CompFile;
using CompLoaderType = PCL.Comp.CompLoaderType;
using CompProject = PCL.Comp.CompProject;
using LocalCompFile = PCL.LocalComp.LocalCompFile;

namespace PCL;

public static partial class CompDependency
{
    public static ModDependencyRequest BuildRequest(
        CompFile file,
        CompProject project,
        string targetMinecraftVersion,
        List<CompLoaderType> targetLoaders,
        string targetModsFolder)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(project);

        var source = GetSource(project.FromCurseForge);
        var dependencies = file
            .Dependencies
            .Where(static dependencyId => !string.IsNullOrWhiteSpace(dependencyId))
            .Select(dependencyId => new ModDependencyReference
            {
                ProjectId = dependencyId,
                Source = source,
                IsRequired = true
            })
            .Concat(
                file
                    .OptionalDependencies
                    .Where(static dependencyId => !string.IsNullOrWhiteSpace(dependencyId))
                    .Select(dependencyId => new ModDependencyReference
                    {
                        ProjectId = dependencyId,
                        Source = source,
                        IsRequired = false
                    }))
            .ToList();

        return new ModDependencyRequest
        {
            TargetMinecraftVersion = targetMinecraftVersion,
            TargetLoaders = ToLoaderNames(targetLoaders),
            RequiredDependencies = dependencies,
            InstalledMods = ScanInstalledMods(targetModsFolder),
            ProjectResolver = ResolveProjectFiles
        };
    }

    public static List<InstalledModIdentity> ScanInstalledMods(string targetModsFolder)
    {
        var result = new List<InstalledModIdentity>();
        if (string.IsNullOrWhiteSpace(targetModsFolder) || !Directory.Exists(targetModsFolder))
            return result;

        var modPaths = Directory
            .EnumerateFiles(targetModsFolder)
            .Where(static path => LocalCompFile.IsModFile(path)
                && !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith(".old", StringComparison.OrdinalIgnoreCase));
        var parsed = LocalModParser.ParseManyAsync(modPaths).GetAwaiter().GetResult();
        result.EnsureCapacity(parsed.Count);
        foreach (var item in parsed)
        {
            if (!item.Succeeded)
            {
                if (item.Error is not null)
                    LauncherCommon.Log(
                        item.Error,
                        $"[CompDeps] 读取已安装 Mod 失败：{item.Path}",
                        LauncherLogLevel.Developer);
                continue;
            }

            AddInstalledMods(item.Jar, result);
        }

        return result;
    }

    private static void AddInstalledMods(JarNode jar, List<InstalledModIdentity> result)
    {
        var primary = LocalModParser.SelectPrimaryMod(jar.Mods);
        var mainId = LocalModParser.GetModId(jar.Mods, primary);
        var main = new InstalledModIdentity
        {
            ModId = mainId
        };
        foreach (var mod in jar.Mods)
        {
            var loader = LocalModParser.ToLoaderName(mod.Loader);
            if (!main.Loaders.Contains(loader, StringComparer.OrdinalIgnoreCase))
                main.Loaders.Add(loader);
        }

        result.Add(main);
        if (jar.NestedJars.Count == 0
            && (primary is null
                || (jar.Mods.Count == 1 && primary.Id == mainId && primary.Provides.Count == 0)))
            return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (mainId is not null) seen.Add(mainId);
        foreach (var node in jar.DescendantsAndSelf())
        {
            foreach (var mod in node.Mods)
            {
                List<string>? loaders = null;
                AddId(mod.Id);
                foreach (var alias in mod.Provides)
                    AddId(alias);

                void AddId(string id)
                {
                    if (string.IsNullOrWhiteSpace(id) || !seen.Add(id)) return;
                    result.Add(
                        new InstalledModIdentity
                        {
                            ModId = id,
                            GameVersions = main.GameVersions,
                            Loaders = loaders ??= [LocalModParser.ToLoaderName(mod.Loader)]
                        });
                }
            }
        }
    }

    public static ModDependencyProject? ResolveProjectFiles(string source, string projectId)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(projectId))
            return null;

        var fromCurseForge =
            string.Equals(source, "CurseForge", StringComparison.OrdinalIgnoreCase);
        var files = Comp.CompFilesGet(projectId, fromCurseForge);
        if (!Comp.compProjectCache.TryGetValue(projectId, out var compProject))
            return null;

        if (compProject.FromCurseForge != fromCurseForge)
            return null;

        return new ModDependencyProject
        {
            ProjectId = compProject.Id,
            Source = source,
            ProjectName = compProject.TranslatedName ?? compProject.RawName,
            Files =
            [
                .. files.Select(compFile => new ModDependencyFile
                {
                    Id = compFile.Id,
                    DisplayName = compFile.DisplayName,
                    Version = compFile.Version,
                    GameVersions = compFile
                            .GameVersions
                            ?.Where(static version =>
                                !string.IsNullOrWhiteSpace(version))
                            .Select(Comp.NormalizeGameVersion)
                            .Where(static version =>
                                !string.IsNullOrWhiteSpace(version))
                            .ToList()
                        ?? [],
                    Loaders = ToLoaderNames(compFile.ModLoaders),
                    ReleaseType = MapReleaseType(compFile.Status),
                    ReleaseDate = compFile.ReleaseDate,
                    RequiredDependencies =
                    [
                        .. compFile
                            .Dependencies
                            .Where(static dependencyId => !string.IsNullOrWhiteSpace(dependencyId))
                            .Select(dependencyId => new ModDependencyReference
                            {
                                ProjectId = dependencyId,
                                Source = source,
                                IsRequired = true
                            })
                    ]
                })
            ]
        };
    }
}
