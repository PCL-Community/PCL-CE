using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Updates;

namespace PCL.Core.ApiV3;

/// <summary>
/// APIv3 公告服务：按当前语言、更新通道、平台与包格式拉取公告， 遵守 <see cref="States.System.AnnounceSolution" />
/// 与旧版 WPF 状态中的已读公告记录配合实现去重。
/// </summary>
public sealed class AnnouncementManager(ApiV3Client? client = null)
{
    private const int MaxUnread = 20;
    private static readonly Lock _ReadGate = new();
    private readonly ApiV3Client _client = client ?? new ApiV3Client();

    public static event Action<IReadOnlySet<string>>? ReadChanged;

    /// <summary>获取本次启动应当展示的未读公告列表（置顶公告优先，按发布时间倒序）。</summary>
    public async Task<IReadOnlyList<ApiV3AnnouncementItem>> FetchUnreadAnnouncementsAsync(
        PCL.Core.App.UpdateChannel? channel = null,
        UpdateTarget? target = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var solution = States.System.AnnounceSolution;
        if (solution > 1)
            return [];

        return await FetchUnreadPagesAsync(
                channel ?? ApiV3Options.SelectedChannel,
                target ?? UpdateTargetDetector.DetectCurrent(),
                GetShowedAnnouncementIds(),
                solution == 1,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<ApiV3AnnouncementListResponse> BrowseAsync(
        PCL.Core.App.UpdateChannel channel,
        UpdateTarget target,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        return _client.GetAnnouncementsAsync(
            LocalizationService.CurrentLanguage.Code,
            ApiV3Options.ToChannelSlug(channel),
            target.Platform,
            target.PackageFormat,
            cursor,
            cancellationToken: cancellationToken);
    }

    internal async Task<IReadOnlyList<ApiV3AnnouncementItem>> FetchUnreadPagesAsync(
        PCL.Core.App.UpdateChannel channel,
        UpdateTarget target,
        ISet<string> showedIds,
        bool importantOnly,
        CancellationToken cancellationToken)
    {
        var locale = LocalizationService.CurrentLanguage.Code;
        var channelSlug = ApiV3Options.ToChannelSlug(channel);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        IReadOnlyList<ApiV3AnnouncementItem> unread = [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var response = await _client
                    .GetAnnouncementsAsync(
                        locale,
                        channelSlug,
                        target.Platform,
                        target.PackageFormat,
                        cursor,
                        MaxUnread,
                        timeout.Token)
                    .ConfigureAwait(false);
                unread = FilterUnread(unread.Concat(response.Items), showedIds, importantOnly);
                cursor = response.NextCursor;
                if (unread.Count >= MaxUnread
                    || string.IsNullOrWhiteSpace(cursor)
                    || !cursors.Add(cursor)
                    || (importantOnly && response.Items.Any(item => !item.Pinned)))
                    break;
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogWrapper.Debug(ex, "ApiV3", "获取 APIv3 启动器公告失败");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return unread.Take(MaxUnread).ToArray();
    }

    public static IReadOnlyList<ApiV3AnnouncementItem> FilterUnread(
        IEnumerable<ApiV3AnnouncementItem> items,
        ISet<string> showedIds,
        bool importantOnly)
    {
        return
        [
            .. items
                .Where(item => !string.IsNullOrWhiteSpace(item.Id))
                .Where(item => !showedIds.Contains(item.Id))
                .Where(item => !importantOnly || item.Pinned)
                .OrderByDescending(item => item.Pinned)
                .ThenByDescending(item => item.PublishedAt)
                .DistinctBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
        ];
    }

    public static HashSet<string> GetShowedAnnouncementIds()
    {
        var raw = States.Hint.ShowedAnnouncements ?? string.Empty;
        return raw
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static void MarkAsShown(IEnumerable<string> announcementIds)
    {
        HashSet<string> showed;
        lock (_ReadGate)
        {
            showed = GetShowedAnnouncementIds();
            var count = showed.Count;
            foreach (var id in announcementIds)
                if (!string.IsNullOrWhiteSpace(id))
                    showed.Add(id.Trim());

            if (showed.Count == count
                || !States.Hint.ShowedAnnouncementsConfig.SetValue(string.Join('|', showed)))
                return;
        }

        ReadChanged?.Invoke(showed);
    }

    public static bool IsSafeActionUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.UserInfo.Length == 0;
    }
}
