using System.IO.Compression;

namespace PCL;

public static partial class LocalComp
{
    public partial class LocalCompFile
    {
        private readonly Lock _loadLock = new();

        private Exception? _fileUnavailableReason;
        private bool _isInfoWithClassAvailable;
        private bool _isInfoWithClassLoaded;
        private bool _isInfoWithoutClassAvailable = false;
        private volatile bool _isLoaded;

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
            _fileUnavailableReason = null;
            _isInfoWithClassLoaded = false;
            _isInfoWithClassAvailable = false;
        }

        private void _ResetMetadata()
        {
            _name = null;
            _description = null;
            _version = null;
            _modId = null;
            possibleModId = [];
        }

        private void _ResetDependencyState()
        {
            _dependencies = new Dictionary<string, string?>();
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
                    _fileUnavailableReason = new FileNotFoundException($"未找到资源文件（{path})");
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
            if (_isLoaded && !forceReload)
                return;
            lock (_loadLock)
            {
                if (_isLoaded && !forceReload)
                    return;
                LoadCore();
            }
        }

        private void LoadCore()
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

            _LoadArchive();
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

        private ZipArchive _OpenArchive()
        {
            return new ZipArchive(
                new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Write | FileShare.Delete));
        }

        private void _LoadArchive()
        {
            ZipArchive? jar = null;
            try
            {
                jar = _OpenArchive();
                var loaderType = _DetectLoader(jar);
                LookupMetadata(jar, loaderType);
            }
            catch (UnauthorizedAccessException ex)
            {
                LauncherCommon.Log(ex, $"资源文件由于无权限无法打开（{path}）", LauncherLogLevel.Developer);
                _fileUnavailableReason = new UnauthorizedAccessException(
                    "没有读取此文件的权限，请尝试右键以管理员身份运行 PCL",
                    ex);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"资源文件无法打开（{path}）", LauncherLogLevel.Developer);
                _fileUnavailableReason = ex;
            }
            finally
            {
                jar?.Dispose();
            }
        }
    }
}