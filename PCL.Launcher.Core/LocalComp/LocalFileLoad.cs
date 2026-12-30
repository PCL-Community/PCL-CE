using PCL.Core.Minecraft.ModParser;
using CompLoaderType = PCL.Comp.CompLoaderType;

namespace PCL;

public static partial class LocalComp
{
    public partial class LocalCompFile
    {
        private readonly Lock _loadLock = new();

        private Exception? _fileUnavailableReason;
        private IReadOnlyList<string> _iconCandidates = [];
        private volatile bool _isLoaded;
        private volatile bool _logoExtractionAttempted;
        private int _logoExtractionQueued;

        internal bool NeedsLocalLogo =>
            !_logoExtractionAttempted && Logo is null && Comp?.LogoUrl is null;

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
            _logoExtractionAttempted = false;
            Volatile.Write(ref _logoExtractionQueued, 0);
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
            _iconCandidates = [];
            _detectedLoaders = [];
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
            Load(null, forceReload);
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

        /// <summary>应用并发批量解析的结果，避免重复读取文件。</summary>
        internal void ApplyParseResult(
            JarParseResult result,
            IReadOnlyList<CompLoaderType>? preferredLoaders = null)
        {
            if (result.Error is OperationCanceledException canceled)
                throw canceled;

            lock (_loadLock)
            {
                Init();

                if (result.Succeeded)
                    ApplyJarNode(result.Jar, preferredLoaders);
                else
                    SetUnavailableFromException(
                        result.Error ?? new InvalidDataException($"无法解析资源文件（{path}）"));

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
                if (_logoExtractionAttempted
                    || Logo is not null
                    || _fileUnavailableReason is not null)
                    return;

                _logoExtractionAttempted = true;
                Logo = JarTree is not null
                    ? LocalArchiveIconExtractor.TryExtractIcon(path, _iconCandidates)
                    : LocalArchiveIconExtractor.TryExtractIcon(path, IsModFile(path));
            }
        }

        /// <summary>将本地图标提取放到后台线程执行，避免阻塞 UI 渲染；提取成功后通知视图刷新。</summary>
        internal void QueueLocalLogoExtraction()
        {
            if (_logoExtractionAttempted
                || Logo is not null
                || IsFolder
                || IsNbtLikeFile()
                || _fileUnavailableReason is not null)
                return;

            if (Interlocked.Exchange(ref _logoExtractionQueued, 1) != 0)
                return;

            _ = Task.Run(() =>
            {
                try
                {
                    var hadLogo = Logo is not null;
                    EnsureLocalLogoExtracted();
                    if (!hadLogo && Logo is not null)
                        OnCompUpdate?.Invoke(this);
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(ex, $"后台提取资源图标失败（{path}）", LauncherLogLevel.Developer);
                }
                finally
                {
                    Volatile.Write(ref _logoExtractionQueued, 0);
                }
            });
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
                var parser = IsModFile(path)
                    ? LocalModParser.FullParser
                    : LocalModParser.ShallowParser;
                var jar = parser.Parse(path);
                ApplyJarNode(jar, preferredLoaders);
            }
            catch (Exception ex)
            {
                SetUnavailableFromException(ex);
            }
        }

        private void ApplyJarNode(JarNode jar, IReadOnlyList<CompLoaderType>? preferredLoaders)
        {
            JarTree = jar;

            var summary = LocalModParser.Summarize(jar, preferredLoaders);
            _modId = summary.ModId;
            _name = summary.Name;
            _version = summary.Version;
            _description = summary.Description;
            _authors = summary.Authors;
            _url = summary.Url;
            _detectedLoaders = summary.Loaders;
            _dependencyLinks = summary.DependencyLinks;
            _iconCandidates =
                LocalArchiveIconExtractor.CollectCandidates(jar.Mods, summary.PrimaryMod);
            _logoExtractionAttempted = _iconCandidates.Count == 0 && !jar.HasPackIcon;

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