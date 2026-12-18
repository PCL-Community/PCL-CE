using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Updates;

namespace PCL.Core.ApiV3;

/// <summary>
/// APIv3 公告服务：按当前语言、更新通道、平台与包格式拉取公告， 遵守 <see cref="States.System.AnnounceSolution" />
/// 与 <see cref="States.ShowedAnnouncements" /> 去重策略。
/// </summary>
public sealed class AnnouncementManager(ApiV3Client? client = null)
{
    private readonly ApiV3Client _client = client ?? new ApiV3Client();

    /// <summary>获取本次启动应当展示的未读公告列表（置顶公告优先，按发布时间倒序）。</summary>
    public async Task<IReadOnlyList<ApiV3AnnouncementItem>> FetchUnreadAnnouncementsAsync(
        UpdateChannel? channel = null,
        UpdateTarget? target = null,
        CancellationToken cancellationToken = default)
    {
        var solution = States.System.AnnounceSolution;
        if (solution > 1)
            return [];

        var showed = GetShowedAnnouncementIds();
        var effectiveTarget = target ?? UpdateTargetDetector.DetectCurrent();
        var channelSlug = ApiV3Options.ToChannelSlug(channel ?? Config.Update.UpdateChannel);

        try
        {
            var response = await _client
                .GetAnnouncementsAsync(
                    channel: channelSlug,
                    platform: effectiveTarget.Platform,
                    packageFormat: effectiveTarget.PackageFormat,
                    limit: 20,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return FilterUnread(response.Items, showed, solution == 1);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWrapper.Warn(ex, "ApiV3", "获取 APIv3 启动器公告失败");
            return [];
        }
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
        ];
    }

    public static HashSet<string> GetShowedAnnouncementIds()
    {
        var raw = States.ShowedAnnouncements ?? string.Empty;
        return raw
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static void MarkAsShown(IEnumerable<string> announcementIds)
    {
        var showed = GetShowedAnnouncementIds();
        var changed = false;
        foreach (var id in announcementIds)
            if (!string.IsNullOrWhiteSpace(id) && showed.Add(id.Trim()))
                changed = true;

        if (changed)
            States.ShowedAnnouncements = string.Join('|', showed);
    }

    public static bool IsSafeActionUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));
    }
}