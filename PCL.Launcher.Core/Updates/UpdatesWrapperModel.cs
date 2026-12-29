using PCL.Core.App.Localization;
using PCL.Core.Utils;

namespace PCL;

public class UpdatesWrapperModel : IUpdateSource
{
    private readonly IEnumerable<IUpdateSource> _sources;
    private IUpdateSource? _announcementSource;
    private IUpdateSource? _versionSource;

    public UpdatesWrapperModel(IEnumerable<IUpdateSource> sources)
    {
        _sources = sources;
    }

    public string SourceName
    {
        get => _versionSource?.SourceName ?? "";
        set => _versionSource?.SourceName = value;
    }

    public bool IsAvailable()
    {
        return _sources.Any(x => x.IsAvailable());
    }

    public bool RefreshCache()
    {
        foreach (var item in _sources)
            try
            {
                if (!item.IsAvailable() || !item.RefreshCache()) continue;
                _versionSource = item;
                return true;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"[Update] {item.SourceName} 暂不可用");
            }

        return false;
    }

    public VersionDataModel GetLatestVersion(UpdateSourceChannel channel, UpdateArch arch)
    {
        return QueryVersion(source => source.GetLatestVersion(channel, arch));
    }

    public bool IsLatest(
        UpdateSourceChannel channel,
        UpdateArch arch,
        SemVer currentVersion,
        int currentVersionCode)
    {
        return QueryVersion(source => source.IsLatest(
            channel,
            arch,
            currentVersion,
            currentVersionCode));
    }

    public bool SupportsAnnouncements => _sources.Any(source => source.SupportsAnnouncements);

    public VersionAnnouncementDataModel GetAnnouncementList()
    {
        return GetAnnouncementListAsync().GetAwaiter().GetResult();
    }

    public async Task<VersionAnnouncementDataModel> GetAnnouncementListAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var item in GetSources(_announcementSource))
            try
            {
                if (!item.SupportsAnnouncements || !item.IsAvailable()) continue;
                var result = await item
                    .GetAnnouncementListAsync(cancellationToken)
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                _announcementSource = item;
                return result;
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                LauncherCommon.Log(ex, $"[Update] {item.SourceName} 无法获取最新公告信息");
            }

        LauncherCommon.Log("[Update] 错误！所有的公告源都无法使用！");
        throw new Exception(Lang.Text("Update.Task.GetAnnouncementFailed"));
    }

    public List<Loading.LoaderBase> GetDownloadLoader(
        UpdateSourceChannel channel,
        UpdateArch arch,
        string output)
    {
        return QueryVersion(source => source.GetDownloadLoader(channel, arch, output));
    }

    private IEnumerable<IUpdateSource> GetSources(IUpdateSource? preferred)
    {
        if (preferred is not null) yield return preferred;
        foreach (var source in _sources)
            if (!ReferenceEquals(source, preferred))
                yield return source;
    }

    private T QueryVersion<T>(Func<IUpdateSource, T> query)
    {
        foreach (var item in GetSources(_versionSource))
            try
            {
                if (!item.IsAvailable()) continue;
                var result = query(item);
                _versionSource = item;
                return result;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"[Update] {item.SourceName} 无法获取最新版本信息");
            }

        LauncherCommon.Log("[Update] 错误！所有的版本源都无法使用！");
        throw new Exception(Lang.Text("Update.Task.GetVersionInfoFailed"));
    }

    public async Task<bool> IsLatestAsync(
        UpdateSourceChannel channel,
        UpdateArch arch,
        SemVer currentVersion,
        int currentVersionCode)
    {
        return await Task.Run(() => IsLatest(channel, arch, currentVersion, currentVersionCode));
    }
}