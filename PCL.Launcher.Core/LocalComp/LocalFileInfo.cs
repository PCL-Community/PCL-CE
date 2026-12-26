using PCL.Core.IO;
using PCL.Core.Minecraft.ModParser;
using PCL.Core.Utils;

namespace PCL;

public static partial class LocalComp
{
    public partial class LocalCompFile(string path)
    {
        public enum LocalFileStatus
        {
            Fine = 0,
            Disabled = 1,
            Unavailable = 2
        }

        /// <summary>资源的文件的地址。</summary>
        public readonly string path = path;

        private string? _authors;
        private IReadOnlyList<ModLoader> _detectedLoaders = [];
        private Dictionary<string, string?> _dependencies = new(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyList<DependencyLink> _dependencyLinks = [];
        private string? _description;
        private int _embeddedJarCount;

        private string? _litematicEnclosingSize;
        private string? _litematicOriginalName;
        private int? _litematicRegionCount;
        private long? _litematicTimeCreated;
        private long? _litematicTimeModified;
        private int? _litematicTotalBlocks;
        private int? _litematicTotalVolume;
        private int? _litematicVersion;

        private string? _modId;
        private string? _name;

        /// <summary>NBT数据是否已加载（用于延迟加载优化）。</summary>
        private bool _nbtDataLoaded;

        private string? _schemOriginalName;
        private int? _spongeVersion;
        private string? _structureAuthor;
        private int? _structureDataVersion;
        private string? _structureGameVersion = null;
        private string? _url;
        private string? _version;

        /// <summary>解析得到的完整 Jar 与 Jar-in-Jar 树（仅压缩包模组可用）。</summary>
        public JarNode? JarTree { get; private set; }

        /// <summary>该文件根 Jar 声明的所有模组。</summary>
        public IReadOnlyList<ModInfo> Mods => JarTree?.Mods ?? [];

        /// <summary>该文件直接内嵌的 JiJ 节点。</summary>
        public IReadOnlyList<JarNode> NestedJars => JarTree?.NestedJars ?? [];

        /// <summary>解析该文件及其内嵌 JiJ 时发现的非致命问题。</summary>
        public IReadOnlyList<JarProblem> JarProblems => JarTree?.Problems ?? [];

        /// <summary>该文件内模组与内嵌 JiJ 之间的依赖链接结果。</summary>
        public IReadOnlyList<DependencyLink> DependencyLinks
        {
            get
            {
                Load();
                return _dependencyLinks;
            }
        }

        /// <summary>检测到的模组加载器列表。</summary>
        public IReadOnlyList<ModLoader> DetectedLoaders
        {
            get
            {
                Load();
                return _detectedLoaders;
            }
        }

        /// <summary>是否包含 Jar-in-Jar 内嵌文件。</summary>
        public bool HasEmbeddedJars
        {
            get
            {
                Load();
                return JarTree is { NestedJars.Count: > 0 };
            }
        }

        /// <summary>递归内嵌的 Jar-in-Jar 数量。</summary>
        public int EmbeddedJarCount
        {
            get
            {
                Load();
                return _embeddedJarCount;
            }
        }

        /// <summary>是否为文件夹项。</summary>
        public bool IsFolder => path.EndsWithF($"{Path.DirectorySeparatorChar}__FOLDER__", true);

        /// <summary>获取实际的文件夹路径（去除 __FOLDER__ 标记）。</summary>
        public string ActualPath =>
            IsFolder
                ? path.Replace($"{Path.DirectorySeparatorChar}__FOLDER__", "")
                : path;

        /// <summary>Mod 资源的完整路径，去除最后的 .disabled 和 .old。</summary>
        public string RawPath => Files.GetPathFromFullPath(path) + RawFileName;

        /// <summary>资源的完整文件名。</summary>
        public string FileName =>
            IsFolder && !string.IsNullOrEmpty(Name)
                ? Name
                : Files.GetFileNameFromPath(path);

        /// <summary>Mod 资源的完整文件名，去除最后的 .disabled 和 .old。</summary>
        public string RawFileName => FileName.Replace(".disabled", "").Replace(".old", "");

        /// <summary>资源的状态。对于 Mod 有 Disabled。</summary>
        public LocalFileStatus State
        {
            get
            {
                Load();
                return !IsFileAvailable
                    ? LocalFileStatus.Unavailable
                    : path.EndsWithF(".disabled", true) || path.EndsWithF(".old", true)
                        ? LocalFileStatus.Disabled
                        : LocalFileStatus.Fine;
            }
        }

        /// <summary>Mod 的名称。若不可用则为 ModID 或无扩展的文件名。</summary>
        public string Name
        {
            get
            {
                if (_name is null)
                    Load();

                _name ??= _modId;
                if (_name is not null)
                    return _name;

                _name = IsFolder
                    ? Files.GetFolderNameFromPath(ActualPath)
                    : Path.GetFileNameWithoutExtension(path);
                return _name;
            }
        }

        /// <summary>Mod 的描述信息。</summary>
        public string? Description
        {
            get
            {
                if (_description is null)
                    Load();
                if (_description is null && _fileUnavailableReason is not null)
                    _description = _fileUnavailableReason.Message;
                return _description;
            }
        }

        /// <summary>文件类型标签。</summary>
        public List<string> Tags
        {
            get
            {
                if (field is not null)
                    return field;

                field = [];
                if (IsFolder)
                {
                    field.Add("Instance.Resource.Item.FolderTag");
                    return field;
                }

                var tag = Path.GetExtension(RawPath).ToLower() switch
                {
                    ".litematic" => "Instance.Resource.Item.LitematicTag",
                    ".schem" or ".schematic" => "Instance.Resource.Item.SchematicTag",
                    ".nbt" => "Instance.Resource.Item.StructureTag",
                    _ => null
                };
                if (tag is not null)
                    field.Add(tag);

                return field;
            }
        }

        /// <summary>Mod 的版本，不保证符合版本格式规范。</summary>
        public string? Version
        {
            get
            {
                if (_version is null)
                    Load();
                return _version;
            }
        }

        /// <summary>用于依赖检查的主 ModID。</summary>
        public string? ModId
        {
            get
            {
                if (_modId is null)
                    Load();
                return _modId;
            }
        }

        /// <summary>Mod 的主页。</summary>
        public string? Url
        {
            get
            {
                if (_url is null)
                    Load();
                return _url;
            }
        }

        /// <summary>Mod 的作者列表。</summary>
        public string? Authors
        {
            get
            {
                if (_authors is null)
                    Load();
                return _authors;
            }
        }

        /// <summary>Litematic 文件的创建时间戳。</summary>
        public long? LitematicTimeCreated
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicTimeCreated;
            }
        }

        /// <summary>Litematic 文件的修改时间戳。</summary>
        public long? LitematicTimeModified
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicTimeModified;
            }
        }

        /// <summary>Schem 读取到的原始名称。</summary>
        public string? SchemOriginalName
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _schemOriginalName;
            }
        }

        /// <summary>Litematic 读取到的原始名称。</summary>
        public string? LitematicOriginalName
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicOriginalName;
            }
        }

        /// <summary>Litematic 文件的版本。</summary>
        public int? LitematicVersion
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicVersion;
            }
        }

        /// <summary>Litematic 文件的包围盒大小。</summary>
        public string? LitematicEnclosingSize
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicEnclosingSize;
            }
        }

        /// <summary>Litematic 文件的区域数量。</summary>
        public int? LitematicRegionCount
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicRegionCount;
            }
        }

        /// <summary>Litematic 文件的总方块数。</summary>
        public int? LitematicTotalBlocks
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicTotalBlocks;
            }
        }

        /// <summary>Litematic 文件的总体积。</summary>
        public int? LitematicTotalVolume
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _litematicTotalVolume;
            }
        }

        /// <summary>原版结构文件的游戏版本。</summary>
        public string? StructureGameVersion
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _structureGameVersion;
            }
        }

        /// <summary>原版结构文件的数据版本。</summary>
        public int? StructureDataVersion
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _structureDataVersion;
            }
        }

        /// <summary>原版结构文件的作者。</summary>
        public string? StructureAuthor
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _structureAuthor;
            }
        }

        /// <summary>Sponge Schematic 文件的版本。</summary>
        public int? SpongeVersion
        {
            get
            {
                LoadNbtDataIfNeeded();
                return _spongeVersion;
            }
        }

        /// <summary>Mod 图标路径。</summary>
        public string? Logo { get; set; }

        /// <summary>未被同文件 JiJ 满足的外部必需依赖项（排除加载器自身）。格式为 ModID - VersionRange。</summary>
        public Dictionary<string, string?> Dependencies
        {
            get
            {
                Load();
                return _dependencies;
            }
        }

        /// <summary>判断该文件（含其所有 JiJ 内嵌模组与 Provides 声明）是否提供了指定 ModID。</summary>
        public bool ContainsModId(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId))
                return false;

            Load();
            if (string.Equals(_modId, modId, StringComparison.OrdinalIgnoreCase))
                return true;

            if (JarTree is null)
                return false;

            foreach (var node in JarTree.DescendantsAndSelf())
            {
                foreach (var mod in node.Mods)
                {
                    if (string.Equals(mod.Id, modId, StringComparison.OrdinalIgnoreCase))
                        return true;
                    if (mod.Provides.Any(p => string.Equals(p, modId, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }

            return false;
        }

        /// <summary>判断该文件（含 JiJ 内嵌模组与 Provides）是否匹配任意候选 ModID。</summary>
        public bool MatchesAnyModId(IReadOnlyCollection<string> modIds)
        {
            if (modIds.Count == 0)
                return false;

            Load();
            var targets = modIds as HashSet<string>;
            if (targets is null || targets.Comparer != StringComparer.OrdinalIgnoreCase)
            {
                targets = new HashSet<string>(modIds.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var id in modIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                        targets.Add(id);
                }

                if (targets.Count == 0)
                    return false;
            }

            if (_modId is not null && targets.Contains(_modId))
                return true;

            if (JarTree is null)
                return false;

            foreach (var node in JarTree.DescendantsAndSelf())
            {
                foreach (var mod in node.Mods)
                {
                    if (targets.Contains(mod.Id) || mod.Provides.Any(targets.Contains))
                        return true;
                }
            }

            return false;
        }
    }
}
