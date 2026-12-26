using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.Logging;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 权威 Minecraft 版本列表存储与刷新管理器。
/// 负责内嵌兜底列表加载、本地缓存读写与在线刷新更新：
/// <list type="bullet">
/// <item>启动时立即加载本地缓存；若缓存不存在或行数少于内嵌兜底列表，则使用内嵌列表。</item>
/// <item>刷新时必须同时获取主源（官方/镜像站）和 UVMC，任一失败视为整次获取失败，继续沿用当前缓存/内嵌列表。</item>
/// <item>获取成功且结果行数大于本地缓存行数时更新本地缓存；内存中的活跃时间线永远不会退化为更短的列表。</item>
/// </list>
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

    /// <summary>默认全局实例，缓存于 <see cref="Paths.SharedLocalData"/>。</summary>
    public static McVersionTimelineStore Default { get; } = new(
        Path.Combine(Paths.SharedLocalData, "Cache", "mc-versions.txt"),
        LoadEmbeddedVersions());

    public McVersionTimelineStore(string cachePath, IReadOnlyList<string> embeddedVersions)
    {
        _cachePath = cachePath;
        _embeddedVersions = embeddedVersions;
        _current = _LoadInitialTimeline();
    }

    /// <summary>当前生效的权威版本时间线快照。</summary>
    public McVersionTimeline Current => _current;

    /// <summary>内嵌兜底列表的行数。</summary>
    public int EmbeddedCount => _embeddedVersions.Count;

    /// <summary>当前本地缓存文件的行数（不存在时为 0）。</summary>
    public int CacheLineCount
    {
        get
        {
            lock (_syncLock)
                return _cacheLineCount;
        }
    }

    /// <summary>活跃版本时间线被更新为新版本列表后触发。</summary>
    public event Action<McVersionTimeline>? TimelineUpdated;

    /// <summary>
    /// 读取编译内嵌在入口程序集（<c>PCL.Launcher</c>）中的兜底版本清单；
    /// 在测试宿主等非入口场景下回退扫描已加载程序集（与 <see cref="Basics.Metadata"/> 一致）。
    /// </summary>
    public static IReadOnlyList<string> LoadEmbeddedVersions()
    {
        using var stream = _OpenEmbeddedStream()
            ?? throw new InvalidOperationException($"未找到内嵌 MC 版本清单资源：{EmbeddedResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return McVersionTimelineBuilder.ParseLines(reader.ReadToEnd());
    }

    private static Stream? _OpenEmbeddedStream()
    {
        var stream = Basics.GetResourceStream(EmbeddedResourcePath)
            ?? Assembly.GetEntryAssembly()?.GetManifestResourceStream(EmbeddedResourceName)
            ?? typeof(McVersionTimelineStore).Assembly.GetManifestResourceStream(EmbeddedResourceName);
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

    /// <summary>
    /// 从已同时获取成功的主源清单与 UVMC 清单生成版本列表并尝试更新缓存与内存快照。
    /// 任一清单为 <see langword="null"/> 时直接视为失败返回 <see langword="false"/>。
    /// </summary>
    public bool TryApplyManifests(JsonObject? primaryManifest, JsonObject? uvmcManifest)
    {
        if (primaryManifest is null || uvmcManifest is null)
            return false;

        var versions = McVersionTimelineBuilder.BuildFromManifests(primaryManifest, uvmcManifest);
        return ApplyFetchedVersions(versions);
    }

    /// <summary>
    /// 应用一次完整拉取生成的版本列表：
    /// 若行数比本地缓存多则更新缓存；若不短于内嵌与当前时间线则更新活跃时间线。
    /// </summary>
    public bool ApplyFetchedVersions(IReadOnlyList<string> fetchedVersions)
    {
        if (fetchedVersions.Count == 0)
            return false;

        McVersionTimeline? updatedTimeline = null;
        lock (_syncLock)
        {
            if (fetchedVersions.Count > _cacheLineCount)
            {
                _WriteCacheLocked(fetchedVersions);
                _cacheLineCount = fetchedVersions.Count;
            }

            var effectiveFloor = Math.Max(_embeddedVersions.Count, _current.Count);
            if (fetchedVersions.Count > effectiveFloor
                || (fetchedVersions.Count == effectiveFloor && !_SequenceEquals(_current.Versions, fetchedVersions)))
            {
                updatedTimeline = new McVersionTimeline(fetchedVersions);
                _current = updatedTimeline;
            }
        }

        if (updatedTimeline is not null)
        {
            LogWrapper.Info("McVersion", $"已更新权威 MC 版本时间线（共 {updatedTimeline.Count} 个版本）");
            TimelineUpdated?.Invoke(updatedTimeline);
        }

        return true;
    }

    /// <summary>
    /// 异步从主源（官方/镜像站）与 UVMC 拉取最新清单并尝试更新缓存与活跃时间线。
    /// 任一源获取失败则整次获取视为失败，返回 <see langword="false"/> 并保留现有缓存/内嵌列表。
    /// </summary>
    public Task<bool> RefreshAsync(
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        McVersionSourcePreference primaryPreference = McVersionSourcePreference.OfficialFirst,
        McVersionSourcePreference uvmcPreference = McVersionSourcePreference.OfficialFirst,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        lock (_syncLock)
        {
            if (!force && _inFlightRefresh is { IsCompleted: false } existing)
                return existing;

            var task = _RefreshCoreAsync(fetchTextAsync, primaryPreference, uvmcPreference, cancellationToken);
            _inFlightRefresh = task;
            return task;
        }
    }

    public Task<bool> RefreshAsync(
        HttpClient httpClient,
        McVersionSourcePreference primaryPreference = McVersionSourcePreference.OfficialFirst,
        McVersionSourcePreference uvmcPreference = McVersionSourcePreference.OfficialFirst,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        return RefreshAsync(
            async (url, ct) => await httpClient.GetStringAsync(url, ct).ConfigureAwait(false),
            primaryPreference,
            uvmcPreference,
            force,
            cancellationToken);
    }

    private async Task<bool> _RefreshCoreAsync(
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        McVersionSourcePreference primaryPreference,
        McVersionSourcePreference uvmcPreference,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await McVersionManifestFetcher.FetchAsync(
                fetchTextAsync,
                primaryPreference,
                uvmcPreference,
                cancellationToken).ConfigureAwait(false);
            return ApplyFetchedVersions(result.Versions);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWrapper.Warn(ex, "McVersion", "拉取权威 MC 版本列表失败，继续使用本地缓存/内嵌列表");
            return false;
        }
    }

    private McVersionTimeline _LoadInitialTimeline()
    {
        IReadOnlyList<string>? cacheVersions = null;
        if (File.Exists(_cachePath))
        {
            cacheVersions = McVersionTimelineBuilder.ParseLines(File.ReadAllText(_cachePath, Encoding.UTF8));
            _cacheLineCount = cacheVersions.Count;
        }

        // 缓存行数少于内嵌列表时使用内嵌列表兜底
        var selected = cacheVersions is not null && cacheVersions.Count >= _embeddedVersions.Count
            ? cacheVersions
            : _embeddedVersions;

        return new McVersionTimeline(selected);
    }

    private void _WriteCacheLocked(IReadOnlyList<string> versions)
    {
        var directory = Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = $"{_cachePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, McVersionTimelineBuilder.FormatLines(versions), new UTF8Encoding(false));
            File.Move(tempPath, _cachePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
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
