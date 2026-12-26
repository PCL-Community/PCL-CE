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
            .GetFiles(targetModsFolder)
            .Where(static path => LocalCompFile.IsModFile(path)
                && !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (modPaths.Length == 0)
            return result;

        var parseResults = LocalModParser
            .ParseManyAsync(modPaths)
            .GetAwaiter()
            .GetResult();

        for (var i = 0; i < modPaths.Length; i++)
        {
            var path = modPaths[i];
            try
            {
                var localFile = new LocalCompFile(path);
                localFile.ApplyParseResult(parseResults[i]);
                if (localFile.State != LocalCompFile.LocalFileStatus.Fine)
                    continue;

                var source = localFile.Comp is null
                    ? null
                    : GetSource(localFile.Comp.FromCurseForge);
                var gameVersions = localFile
                        .CompFile?.GameVersions
                        ?.Where(static version => !string.IsNullOrWhiteSpace(version))
                        .Select(Comp.NormalizeGameVersion)
                        .Where(static version => !string.IsNullOrWhiteSpace(version))
                        .ToList()
                    ?? [];
                var loaders = ToLoaderNames(localFile.CompFile?.ModLoaders);
                if (loaders.Count == 0 && localFile.DetectedLoaders.Count > 0)
                {
                    loaders =
                    [
                        .. localFile.DetectedLoaders
                            .Select(LocalModParser.ToLoaderName)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                    ];
                }

                string? sourceProjectId = null;
                string? resolvedSource = null;
                if (!string.IsNullOrWhiteSpace(localFile.Comp?.Id)
                    && !string.IsNullOrWhiteSpace(source))
                {
                    sourceProjectId = localFile.Comp.Id;
                    resolvedSource = source;
                }
                else if (!string.IsNullOrWhiteSpace(localFile.CompFile?.ProjectId))
                {
                    sourceProjectId = localFile.CompFile.ProjectId;
                    resolvedSource = GetSource(localFile.CompFile.FromCurseForge);
                }

                result.Add(
                    new InstalledModIdentity
                    {
                        SourceProjectId = sourceProjectId,
                        Source = resolvedSource,
                        ModId = localFile.ModId,
                        GameVersions = gameVersions,
                        Loaders = loaders
                    });

                if (localFile.JarTree is null)
                    continue;

                var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(localFile.ModId))
                    seenIds.Add(localFile.ModId);

                foreach (var node in localFile.JarTree.DescendantsAndSelf())
                {
                    foreach (var mod in node.Mods)
                    {
                        var modLoaderList = new List<string> { LocalModParser.ToLoaderName(mod.Loader) };
                        foreach (var id in mod.Provides.Prepend(mod.Id))
                        {
                            if (string.IsNullOrWhiteSpace(id) || !seenIds.Add(id))
                                continue;

                            result.Add(
                                new InstalledModIdentity
                                {
                                    SourceProjectId = null,
                                    Source = null,
                                    ModId = id,
                                    GameVersions = gameVersions,
                                    Loaders = modLoaderList
                                });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"[CompDeps] 读取已安装 Mod 失败：{path}",
                    LauncherLogLevel.Developer);
            }
        }

        return result;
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
