using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.Logging;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// mc-versions 列表存储与刷新管理器：
/// 启动时优先读本地缓存（不足内嵌行数时用内嵌兜底）；联网拉取成功后长度与缓存不一致即更新缓存。
/// </summary>
public sealed class McVersionTimelineStore
{
    public const string EmbeddedResourcePath = "Resources/mc-versions.txt";
    public const string EmbeddedResourceName = "PCL.Resources.mc-versions.txt";

    private readonly Lock _syncLock = new();
    private readonly string _cachePath;
    private readonly IReadOnlyList<string> _embeddedVersions;
    private int _cacheLineCount;
    private volatile McVersionTimeline _current;
    private Task<bool>? _inFlightRefresh;

    public static McVersionTimelineStore Default { get; } = new(
        Path.Combine(Paths.SharedLocalData, "Cache", "mc-versions.txt"),
        LoadEmbeddedVersions());

    public McVersionTimelineStore(string cachePath, IReadOnlyList<string> embeddedVersions)
    {
        _cachePath = cachePath;
        _embeddedVersions = embeddedVersions;
        _current = _LoadInitialTimeline();
    }

    public McVersionTimeline Current => _current;

    public event Action<McVersionTimeline>? TimelineUpdated;

    public static IReadOnlyList<string> LoadEmbeddedVersions()
    {
        using var stream = _OpenEmbeddedStream()
            ?? throw new InvalidOperationException($"未找到内嵌 mc-versions 列表资源：{EmbeddedResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return McVersionListGenerator.ParseLines(reader.ReadToEnd());
    }

    public bool ApplyManifests(JsonObject primaryManifest, JsonObject uvmcManifest) =>
        ApplyVersions(McVersionListGenerator.BuildFromManifests(primaryManifest, uvmcManifest));

    public bool ApplyVersions(IReadOnlyList<string> fetchedVersions)
    {
        if (fetchedVersions.Count == 0)
            return false;

        McVersionTimeline? updatedTimeline = null;
        lock (_syncLock)
        {
            if (fetchedVersions.Count != _cacheLineCount && _TryWriteCacheLocked(fetchedVersions))
                _cacheLineCount = fetchedVersions.Count;

            var targetVersions = fetchedVersions.Count >= _embeddedVersions.Count
                ? fetchedVersions
                : _embeddedVersions;

            if (!_SequenceEquals(_current.Versions, targetVersions))
            {
                updatedTimeline = new McVersionTimeline(targetVersions);
                _current = updatedTimeline;
            }
        }

        if (updatedTimeline is not null)
        {
            LogWrapper.Info("McVersion", $"已更新 mc-versions 列表（共 {updatedTimeline.Count} 个版本）");
            TimelineUpdated?.Invoke(updatedTimeline);
        }

        return true;
    }

    public Task<bool> RefreshAsync(
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        bool preferMirror = false,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        lock (_syncLock)
        {
            if (!force && _inFlightRefresh is { IsCompleted: false } existing)
                return existing;

            var task = _RefreshCoreAsync(fetchTextAsync, preferMirror, cancellationToken);
            _inFlightRefresh = task;
            return task;
        }
    }

    private async Task<bool> _RefreshCoreAsync(
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        bool preferMirror,
        CancellationToken cancellationToken)
    {
        try
        {
            var versions = await McVersionListGenerator
                .FetchAsync(fetchTextAsync, preferMirror, cancellationToken)
                .ConfigureAwait(false);
            return ApplyVersions(versions);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWrapper.Warn(ex, "McVersion", "拉取 mc-versions 列表失败，继续使用本地缓存/内嵌列表");
            return false;
        }
    }

    private McVersionTimeline _LoadInitialTimeline()
    {
        IReadOnlyList<string>? cacheVersions = null;
        if (File.Exists(_cachePath))
        {
            try
            {
                cacheVersions = McVersionListGenerator.ParseLines(File.ReadAllText(_cachePath, Encoding.UTF8));
                _cacheLineCount = cacheVersions.Count;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "McVersion", "读取 mc-versions 列表缓存失败，将回退使用内嵌兜底列表");
            }
        }

        var selected = cacheVersions is not null && cacheVersions.Count >= _embeddedVersions.Count
            ? cacheVersions
            : _embeddedVersions;

        return new McVersionTimeline(selected);
    }

    private bool _TryWriteCacheLocked(IReadOnlyList<string> versions)
    {
        var tempPath = $"{_cachePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(tempPath, McVersionListGenerator.FormatLines(versions), new UTF8Encoding(false));
            File.Move(tempPath, _cachePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "McVersion", "写入 mc-versions 列表缓存失败，仅在内存中更新当前列表");
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // 忽略清理临时文件失败
            }

            return false;
        }
    }

    private static Stream? _OpenEmbeddedStream()
    {
        var stream = Basics.GetResourceStream(EmbeddedResourcePath)
            ?? Assembly.GetEntryAssembly()?.GetManifestResourceStream(EmbeddedResourceName);
        if (stream is not null)
            return stream;

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            stream = assembly.GetManifestResourceStream(EmbeddedResourceName);
            if (stream is not null)
                return stream;
        }

        return null;
    }

    private static bool _SequenceEquals(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
            return false;
        for (var i = 0; i < left.Count; i++)
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                return false;
        return true;
    }
}
