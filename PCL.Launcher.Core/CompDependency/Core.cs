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
        string targetModsFolder,
        string? instancePath = null)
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
            InstalledMods = ScanInstalledMods(targetModsFolder, targetMinecraftVersion, targetLoaders, instancePath),
            ProjectResolver = ResolveProjectFiles
        };
    }

    public static List<InstalledModIdentity> ScanInstalledMods(
        string targetModsFolder,
        string? minecraftVersion = null,
        IReadOnlyList<CompLoaderType>? targetLoaders = null,
        string? instancePath = null)
    {
        var result = new List<InstalledModIdentity>();
        if (string.IsNullOrWhiteSpace(targetModsFolder) || !Directory.Exists(targetModsFolder))
            return result;

        var modPaths = Directory
            .GetFiles(targetModsFolder)
            .Where(LocalCompFile.IsModFile)
            .ToArray();
        if (modPaths.Length == 0)
            return result;

        var parseResults = LocalModParser
            .ParseManyAsync(modPaths, instancePath: instancePath)
            .GetAwaiter()
            .GetResult();

        var files = new List<(string Path, LocalCompFile File, JijInstanceRoot Root)>();
        for (var i = 0; i < modPaths.Length; i++)
        {
            try
            {
                var file = new LocalCompFile(modPaths[i]);
                file.ApplyParseResult(parseResults[i]);
                if (file.JarTree is not null)
                    files.Add((modPaths[i], file, new JijInstanceRoot(file.JarTree,
                        file.State == LocalCompFile.LocalFileStatus.Fine)));
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"[CompDeps] 读取已安装 Mod 失败：{modPaths[i]}", LauncherLogLevel.Developer);
            }
        }
        var targets = targetLoaders is { Count: > 0 }
            ? targetLoaders.Distinct().Select(requested => new JijTarget(
                Enum.TryParse<McModInfo.Parser.ModLoader>(requested.ToString(), out var parsedLoader)
                    ? parsedLoader : null, minecraftVersion)).ToArray()
            : [new JijTarget(MinecraftVersion: minecraftVersion)];
        var selections = targets.Select(target => (Target: target,
            Selection: JijProviderSelection.Select(files.Select(item => item.Root), target))).ToArray();
        foreach (var entry in files)
        {
            var path = entry.Path;
            try
            {
                var localFile = entry.File;
                if (!entry.Root.Enabled)
                    continue;
                var applicable = selections.Where(item => item.Selection.IsSelected(entry.Root, entry.Root.Jar)).ToArray();
                var compatibleRoots = entry.Root.Jar.Mods.Where(mod => targets.Any(target =>
                    JijDependencySemantics.EvaluateTarget(mod, target) == JijVersionMatch.Satisfied)
                    && JijVersionSemantics.Evaluate(mod.Version, "*", mod.Loader) == JijVersionMatch.Satisfied).ToArray();
                if (applicable.Length == 0 && compatibleRoots.Length == 0)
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

                var primary = LocalModParser.SelectPrimaryMod(compatibleRoots, targetLoaders);
                if (primary is null && entry.Root.Jar.Mods.Count > 0)
                    continue;

                result.Add(
                    new InstalledModIdentity
                    {
                        SourceProjectId = sourceProjectId,
                        Source = resolvedSource,
                        ModId = primary?.Id ?? localFile.ModId,
                        GameVersions = gameVersions,
                        Loaders = primary is null ? loaders : [LocalModParser.ToLoaderName(primary.Loader)]
                    });

                if (localFile.JarTree is null)
                    continue;

                var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var primaryId = primary?.Id ?? localFile.ModId;
                if (!string.IsNullOrWhiteSpace(primaryId))
                    seenIds.Add(primaryId);

                var providers = applicable.SelectMany(item => item.Selection.Candidates
                        .Where(candidate => ReferenceEquals(candidate.Root, entry.Root)
                            && candidate.Status == JijSelectionStatus.Selected)
                        .SelectMany(candidate => candidate.Jar.Mods
                            .Where(mod => JijDependencySemantics.EvaluateTarget(mod, item.Target) == JijVersionMatch.Satisfied)
                            .Select(mod => new JijProvider(candidate.Jar, mod))))
                    .Concat(compatibleRoots.Select(mod => new JijProvider(entry.Root.Jar, mod)))
                    .Distinct();
                foreach (var provider in providers)
                {
                    var mod = provider.Mod;
                    if (JijVersionSemantics.Evaluate(mod.Version, "*", mod.Loader) != JijVersionMatch.Satisfied)
                        continue;
                    var modLoaderList = new List<string> { LocalModParser.ToLoaderName(mod.Loader) };
                    foreach (var candidateId in mod.Provides.Prepend(mod.Id))
                    {
                        if (string.IsNullOrWhiteSpace(candidateId)
                            || DependencyIds.IsPlatform(candidateId)
                            || !seenIds.Add(candidateId))
                            continue;

                        result.Add(
                            new InstalledModIdentity
                            {
                                ModId = candidateId,
                                GameVersions = gameVersions,
                                Loaders = modLoaderList
                            });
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
