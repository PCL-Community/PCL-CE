using System;
using System.IO;
using System.Text.Json.Nodes;
using PCL.Core.IO;
using PCL.Core.Logging;

namespace PCL.Core.Minecraft.Instance;

/// <summary>Minecraft 实例的身份、路径和已加载的版本元数据。</summary>
public sealed class MinecraftInstance
{
    private readonly InstanceIsolationSettings _isolationSettings;

    public MinecraftInstanceState State = MinecraftInstanceState.Error;
    private bool _hasCachedInfo;
    private MinecraftInstanceInfo _info = new();
    private string _inheritInstanceName = string.Empty;
    private JsonObject? _jarVersionJson;
    private bool _jarVersionRead;
    private JsonObject? _json;
    private string? _jsonText;
    private DateTime _releaseTime = new(1970, 1, 1, 15, 0, 0);
    private string _workingDirectory = string.Empty;

    public MinecraftInstance(
        string instanceDirectory,
        string? gameDirectory = null,
        InstanceIsolationSettings? isolationSettings = null)
    {
        _isolationSettings = isolationSettings ?? InstanceIsolationSettings.Default;
        instanceDirectory = Path.GetFullPath(instanceDirectory);
        Directory = MinecraftInstancePaths.EnsureTrailingSeparator(instanceDirectory);
        Name = new DirectoryInfo(Directory).Name;
        GameDirectory = MinecraftInstancePaths.EnsureTrailingSeparator(
            Path.GetFullPath(gameDirectory ?? _InferGameDirectory(Directory)));
        JsonPath = MinecraftInstanceLoader.FindJsonPath(Directory, Name);
        JarPath = Path.Combine(Directory, Name + ".jar");
    }

    public MinecraftInstanceError Error { get; private set; }
    public string? ErrorMessage { get; private set; }

    public string Name { get; }
    public string Directory { get; }
    public string GameDirectory { get; }
    public string JsonPath { get; }
    public string JarPath { get; }
    public string LibrariesDirectory => Path.Combine(GameDirectory, "libraries");
    public string AssetsDirectory => Path.Combine(GameDirectory, "assets");

    public string WorkingDirectory
    {
        get
        {
            _EnsureLoaded();
            return _workingDirectory;
        }
        private set => _workingDirectory = value;
    }

    public bool IsLoaded { get; private set; }

    public bool IsHmclFormat { get; set; }
    public bool IsOldJson => Json["minecraftArguments"]?.ToString() is { Length: > 0 };

    public bool Moddable
    {
        get
        {
            var info = Info;
            return info.HasFabric
                || info.HasLegacyFabric
                || info.HasQuilt
                || info.HasForge
                || info.HasLiteLoader
                || info.HasNeoForge
                || info.HasCleanroom
                || info.HasLabyMod;
        }
    }

    public string InheritInstanceName
    {
        get
        {
            _EnsureLoaded();
            return _inheritInstanceName;
        }
    }

    public DateTime ReleaseTime
    {
        get
        {
            if (!_hasCachedInfo) _EnsureLoaded();
            return _releaseTime;
        }
    }

    public MinecraftInstanceInfo Info
    {
        get
        {
            if (!_hasCachedInfo) _EnsureLoaded();
            return _info;
        }
    }

    public string JsonText
    {
        get
        {
            _EnsureLoaded();
            return _jsonText ?? string.Empty;
        }
    }

    public JsonObject Json
    {
        get
        {
            _EnsureLoaded();
            return _json!;
        }
    }

    public JsonObject? JarVersionJson
    {
        get
        {
            _EnsureLoaded();
            if (_jarVersionRead) return _jarVersionJson;
            _jarVersionJson = MinecraftInstanceLoader.ReadJarVersionJson(JarPath);
            _jarVersionRead = true;
            return _jarVersionJson;
        }
    }

    public string AssetsIndexName => _ResolveAssetName("id");
    public string AssetsIndex => _ResolveAssetName("assets");

    public void ApplyCachedInfo(MinecraftInstanceInfo info, DateTime releaseTime)
    {
        _releaseTime = releaseTime;
        _hasCachedInfo = true;
        _info = info;
    }

    public MinecraftInstance Load()
    {
        try
        {
            if (!Check()) return this;
            _ = Info;
        }
        catch (Exception ex)
        {
            _SetError(MinecraftInstanceError.Unknown, ex.Message);
            LogWrapper.Error(ex, "Instance", $"加载实例失败：{Name}");
        }
        finally
        {
            IsLoaded = true;
        }

        return this;
    }

    public bool Check()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            _SetError(MinecraftInstanceError.NotFound);
            return false;
        }

        try
        {
            System.IO.Directory.CreateDirectory(Path.Combine(Directory, "PCL"));
            Directories.EnsureWritable(Path.Combine(Directory, "PCL"));
        }
        catch (Exception ex)
        {
            _SetError(MinecraftInstanceError.NoPermission);
            LogWrapper.Warn(ex, "Instance", "没有访问实例文件夹的权限");
            return false;
        }

        try
        {
            _ = Json;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Instance", "实例 JSON 可用性检查失败");
            _SetError(MinecraftInstanceError.InvalidJson, ex.Message);
            return false;
        }

        if (string.IsNullOrEmpty(Info.VanillaName)
            || Info.VanillaName == MinecraftInstanceInfo.UnknownVanillaName)
        {
            _SetError(MinecraftInstanceError.UnknownVersion);
            return false;
        }

        try
        {
            if (!string.IsNullOrEmpty(InheritInstanceName))
            {
                var inherit = Path.Combine(
                    Path.GetDirectoryName(Directory.TrimEnd(Path.DirectorySeparatorChar)) ?? "",
                    InheritInstanceName,
                    $"{InheritInstanceName}.json");
                if (!File.Exists(inherit))
                {
                    _SetError(MinecraftInstanceError.MissingInherit, InheritInstanceName);
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            _SetError(MinecraftInstanceError.Unknown, ex.Message);
            return false;
        }

        Error = MinecraftInstanceError.None;
        ErrorMessage = null;
        return true;
    }

    private void _SetError(MinecraftInstanceError error, string? message = null)
    {
        Error = error;
        ErrorMessage = message;
        State = MinecraftInstanceState.Error;
    }

    private string _ResolveAssetName(string key)
    {
        var current = this;
        while (true)
        {
            var node = current.Json["assetIndex"]?[key]
                ?? (key == "assets" ? current.Json["assets"] : null);
            if (node is not null)
                return node.ToString();
            if (string.IsNullOrEmpty(current.InheritInstanceName))
                return "legacy";
            current = new MinecraftInstance(
                Path.Combine(current.GameDirectory, "versions", current.InheritInstanceName),
                current.GameDirectory);
        }
    }

    private void _EnsureLoaded()
    {
        if (IsLoaded)
            return;
        if (Name.Length == 0)
            throw new MinecraftInstanceException("实例目录名称为空。");
        if (!System.IO.Directory.Exists(Directory))
            throw new MinecraftInstanceException($"实例目录不存在：{Directory}");

        _LoadInternal();
        IsLoaded = true;
    }

    private void _LoadInternal()
    {
        var version = MinecraftInstanceLoader.Load(JsonPath, GameDirectory, Name);
        _jsonText = version.JsonText;
        _json = version.Json;
        _inheritInstanceName = version.InheritInstanceName;
        IsHmclFormat = version.IsHmclFormat;
        IsLoaded = true;
        _hasCachedInfo = false;
        _ParseMetadata();
    }

    private void _ParseMetadata()
    {
        _jarVersionJson = MinecraftInstanceLoader.ReadJarVersionJson(JarPath);
        _jarVersionRead = true;
        var metadata = MinecraftLoaderDetector.Detect(
            new MinecraftVersionJson(Json, JsonText, InheritInstanceName, IsHmclFormat),
            Name,
            Directory,
            GameDirectory,
            _jarVersionJson,
            _isolationSettings);
        _releaseTime = metadata.ReleaseTime;
        _info = metadata.Info;
        State = metadata.State;
        WorkingDirectory = metadata.WorkingDirectory;
    }

    private static string _InferGameDirectory(string instanceDirectory)
    {
        var parent = Path.GetDirectoryName(instanceDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var versions = parent is null
            ? null
            : Path.GetDirectoryName(parent);
        return versions ?? instanceDirectory;
    }

    public override string ToString()
    {
        return $"{Name} ({Info.VanillaName})";
    }

    public override bool Equals(object? obj)
    {
        return obj is MinecraftInstance other
            && string.Equals(Directory, other.Directory, StringComparison.Ordinal);
    }

    public override int GetHashCode()
    {
        return Directory.GetHashCode(StringComparison.Ordinal);
    }

    public static bool operator ==(MinecraftInstance? left, MinecraftInstance? right)
    {
        return ReferenceEquals(left, right) || (left is not null && left.Equals(right));
    }

    public static bool operator !=(MinecraftInstance? left, MinecraftInstance? right)
    {
        return !(left == right);
    }
}

public sealed class MinecraftInstanceException(
    string message,
    Exception? inner = null)
    : Exception(message, inner);

/// <summary>实例加载失败的领域原因。</summary>
public enum MinecraftInstanceError
{
    None,
    NotFound,
    NoPermission,
    InvalidJson,
    UnknownVersion,
    MissingInherit,
    Unknown
}

/// <summary>实例的版本类型。</summary>
public enum MinecraftInstanceState
{
    Error,
    Original,
    Snapshot,
    Fool,
    OptiFine,
    Old,
    Forge,
    NeoForge,
    LiteLoader,
    Fabric,
    LegacyFabric,
    Quilt,
    Cleanroom,
    LabyMod
}