using McModInfo.Parser;
using CompLoaderType = PCL.Comp.CompLoaderType;

namespace PCL;

public static partial class LocalComp
{
    public partial class LocalCompFile
    {
        private readonly Lock _loadLock = new();

        private Exception? _fileUnavailableReason;
        private volatile bool _isLoaded;
        private bool _logoExtractionAttempted;

        public bool IsFileAvailable
        {
            get
            {
                Load();
                return _fileUnavailableReason is null;
            }
        }

        public Exception FileUnavailableReason
        {
            get
            {
                Load();
                return _fileUnavailableReason!;
            }
        }

        private void Init()
        {
            _ResetMetadata();
            _ResetDependencyState();
            _isLoaded = false;
            IsMetadataPending = false;
            MetadataCompletionError = null;
            _logoExtractionAttempted = false;
            _fileUnavailableReason = null;
        }

        private void _ResetMetadata()
        {
            _name = null;
            _description = null;
            _version = null;
            _modId = null;
            _authors = null;
            _url = null;
            Logo = null;
            JarTree = null;
            IsJarTreeComplete = false;
            _detectedLoaders = [];
            _embeddedJarCount = 0;
        }

        private void _ResetDependencyState()
        {
            _dependencies = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            _dependencyLinks = [];
        }

        public void LoadBasicInfo()
        {
            try
            {
                if (IsFolder)
                {
                    _isLoaded = true;
                    return;
                }

                if (!File.Exists(path))
                {
                    _fileUnavailableReason = new FileNotFoundException($"未找到资源文件（{path}）");
                    _isLoaded = true;
                    return;
                }

                if (IsNbtLikeFile())
                {
                    _name = Path.GetFileNameWithoutExtension(path);
                    _isLoaded = true;
                    return;
                }

                Load();
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"加载基本信息失败：{path}");
            }
        }

        public void LoadNbtDataIfNeeded()
        {
            try
            {
                if (_nbtDataLoaded)
                    return;

                LoadNbtDataByExtension();
                _nbtDataLoaded = true;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"延迟加载NBT数据失败：{path}");
            }
        }

        public void Load(bool forceReload = false)
        {
            Load(preferredLoaders: null, forceReload);
        }

        public void Load(IReadOnlyList<CompLoaderType>? preferredLoaders, bool forceReload = false)
        {
            if (_isLoaded && !forceReload)
                return;

            lock (_loadLock)
            {
                if (_isLoaded && !forceReload)
                    return;
                LoadCore(preferredLoaders);
            }
        }

        public bool IsJarTreeComplete { get; private set; }
        internal CancellationToken MetadataCancellation { get; set; }
        public bool IsMetadataPending
        {
            get => field && !MetadataCancellation.IsCancellationRequested;
            internal set;
        }
        public Exception? MetadataCompletionError { get; private set; }

        internal bool TryApplyMetadataSnapshot(LocalCompFile snapshot, LocalCompFileStamp stamp)
        {
            lock (_loadLock)
            {
                if (!stamp.Matches(path))
                    return false;
                IsMetadataPending = false;
                MetadataCompletionError = snapshot._fileUnavailableReason;
                if (snapshot._fileUnavailableReason is not null)
                {
                    IsJarTreeComplete = false;
                    return true;
                }
                _name = snapshot._name;
                _description = snapshot._description;
                _version = snapshot._version;
                _modId = snapshot._modId;
                _authors = snapshot._authors;
                _url = snapshot._url;
                JarTree = snapshot.JarTree;
                _detectedLoaders = snapshot._detectedLoaders;
                _embeddedJarCount = snapshot._embeddedJarCount;
                _dependencies = snapshot._dependencies;
                _dependencyLinks = snapshot._dependencyLinks;
                _fileUnavailableReason = snapshot._fileUnavailableReason;
                IsJarTreeComplete = snapshot.IsJarTreeComplete;
                IsMetadataPending = false;
                _isLoaded = true;
                return true;
            }
        }

        /// <summary>应用并发批量解析的结果，避免重复读取文件。</summary>
        internal void ApplyParseResult(
            JarParseResult result,
            IReadOnlyList<CompLoaderType>? preferredLoaders = null,
            bool full = true)
        {
            if (result.Error is OperationCanceledException canceled)
                throw canceled;

            lock (_loadLock)
            {
                Init();

                if (result.Succeeded)
                {
                    ApplyJarNode(result.Jar, preferredLoaders);
                    IsJarTreeComplete = full && !result.Jar.DescendantsAndSelf().Any(node => node.Problems.Count != 0);
                }
                else
                {
                    SetUnavailableFromException(result.Error ?? new InvalidDataException($"无法解析资源文件（{path}）"));
                }

                _isLoaded = true;
            }
        }

        /// <summary>在尚未获取在线图标时按需提取压缩包内的本地图标。</summary>
        internal void EnsureLocalLogoExtracted()
        {
            if (_logoExtractionAttempted || Logo is not null || IsFolder || IsNbtLikeFile())
                return;

            lock (_loadLock)
            {
                if (_logoExtractionAttempted || Logo is not null || _fileUnavailableReason is not null)
                    return;

                _logoExtractionAttempted = true;
                var isModArchive = JarTree is { Mods.Count: > 0 } || IsModFile(path);
                Logo = LocalArchiveIconExtractor.TryExtractIcon(path, isModArchive);
            }
        }

        private void LoadCore(IReadOnlyList<CompLoaderType>? preferredLoaders)
        {
            Init();

            if (_RejectInvalidPath())
                return;

            if (IsFolder)
            {
                if (!Directory.Exists(ActualPath))
                    _fileUnavailableReason = new DirectoryNotFoundException(
                        $"未找到文件夹（{ActualPath}）");

                _isLoaded = true;
                return;
            }

            if (!File.Exists(path))
            {
                _fileUnavailableReason = new FileNotFoundException($"未找到资源文件（{path}）");
                _isLoaded = true;
                return;
            }

            if (IsNbtLikeFile())
            {
                _LoadNbtData();
                _isLoaded = true;
                return;
            }

            _LoadArchive(preferredLoaders);
            _isLoaded = true;
        }

        private bool _RejectInvalidPath()
        {
            if (path.Length >= 2)
                return false;
            _fileUnavailableReason = new FileNotFoundException($"错误的资源文件路径（{path}）");
            _isLoaded = true;
            return true;
        }

        private bool IsNbtLikeFile()
        {
            return path.EndsWithF(".litematic", true)
                || path.EndsWithF(".nbt", true)
                || path.EndsWithF(".schem", true)
                || path.EndsWithF(".schematic", true);
        }

        private void LoadNbtDataByExtension()
        {
            if (path.EndsWithF(".litematic", true))
                LoadLitematicNbtData();
            else if (path.EndsWithF(".nbt", true))
                LoadStructureNbtData();
            else if (path.EndsWithF(".schem", true))
                LoadSchemNbtData();
            else if (path.EndsWithF(".schematic", true))
                LoadSchematicNbtData();
        }

        private void _LoadNbtData()
        {
            try
            {
                _name = Path.GetFileNameWithoutExtension(path);
                LoadNbtDataByExtension();
                _nbtDataLoaded = true;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"投影文件信息获取失败（{path}）", LauncherLogLevel.Developer);
                _fileUnavailableReason = ex;
            }
        }

        private void _LoadArchive(IReadOnlyList<CompLoaderType>? preferredLoaders)
        {
            try
            {
                var parser = IsModFile(path) ? BudgetedJarParser.Full : BudgetedJarParser.Shallow;
                var jar = parser.Parse(path);
                ApplyJarNode(jar, preferredLoaders);
                IsJarTreeComplete = IsModFile(path) && !jar.DescendantsAndSelf().Any(node => node.Problems.Count != 0);
            }
            catch (Exception ex)
            {
                SetUnavailableFromException(ex);
            }
        }

        private void ApplyJarNode(JarNode jar, IReadOnlyList<CompLoaderType>? preferredLoaders)
        {
            JarTree = jar;
            _embeddedJarCount = jar.NestedJars.Count == 0 ? 0 : jar.Descendants().Count();

            var summary = LocalModParser.Summarize(jar, preferredLoaders);
            _modId = summary.ModId;
            _name = summary.Name;
            _version = summary.Version;
            _description = summary.Description;
            _authors = summary.Authors;
            _url = summary.Url;
            _detectedLoaders = summary.Loaders;
            _dependencyLinks = summary.DependencyLinks;

            _dependencies = new Dictionary<string, string?>(
                summary.ExternalDependencies,
                StringComparer.OrdinalIgnoreCase);
        }

        private void SetUnavailableFromException(Exception ex)
        {
            if (ex is UnauthorizedAccessException)
            {
                LauncherCommon.Log(ex, $"资源文件由于无权限无法打开（{path}）", LauncherLogLevel.Developer);
                _fileUnavailableReason = new UnauthorizedAccessException(
                    "没有读取此文件的权限，请尝试右键以管理员身份运行 PCL CE",
                    ex);
                return;
            }

            LauncherCommon.Log(ex, $"资源文件无法打开（{path}）", LauncherLogLevel.Developer);
            _fileUnavailableReason = ex;
        }
    }
}
