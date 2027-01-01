using System.Collections.Generic;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Updates;
using PCL.Core.Utils;
using PCL.Core.Utils.OS;
using PCL.Network;

namespace PCL;

/// <summary>Windows pre-Avalonia 版本的 APIv3 更新后端。</summary>
public sealed class ApiV3UpdateSource : IUpdateSource
{
    private readonly ApiV3Client _client = new();
    private readonly object _sync = new();
    private readonly Dictionary<(PCL.Core.App.UpdateChannel Channel, UpdateArch Arch), UpdateReleaseInfo?> _releases = [];

    public string SourceName { get; set; } = "APIv3";

    public bool IsAvailable() => _client.Options.IsConfigured;

    public bool RefreshCache()
    {
        _GetRelease(Config.Update.UpdateChannel, _GetCurrentArch(), true);
        return true;
    }

    public VersionDataModel GetLatestVersion(UpdateChannel channel, UpdateArch arch)
    {
        var release = _GetRelease(_ToCoreChannel(channel), arch, false);
        if (release is null)
            return _CreateCurrentVersion();

        var changelog = release.EffectiveChangelog;
        if (!string.IsNullOrWhiteSpace(release.ReleaseId))
        {
            try
            {
                changelog = _client
                    .GetReleaseNotesAsync(
                        release.ReleaseId,
                        LocalizationService.CurrentLanguage.Code)
                    .GetAwaiter()
                    .GetResult()
                    .NotesMarkdown;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, "[Update] APIv3 发布说明获取失败，使用清单中的说明");
            }
        }

        return new VersionDataModel
        {
            Source = SourceName,
            VersionCode = release.VersionCode,
            VersionName = release.VersionName,
            Sha256 = release.AssetSha256,
            Changelog = changelog
        };
    }

    public bool IsLatest(
        UpdateChannel channel,
        UpdateArch arch,
        SemVer currentVersion,
        int currentVersionCode)
    {
        var release = _GetRelease(_ToCoreChannel(channel), arch, false);
        if (release is null)
            return true;

        if (release.VersionCode > currentVersionCode)
            return false;

        return SemVer.Parse(release.VersionName) <= currentVersion;
    }

    public VersionAnnouncementDataModel GetAnnouncementList()
    {
        var response = _client
            .GetAnnouncementsAsync(
                LocalizationService.CurrentLanguage.Code,
                ApiV3Options.ToChannelSlug(Config.Update.UpdateChannel),
                "windows",
                "portable",
                limit: 50)
            .GetAwaiter()
            .GetResult();

        return new VersionAnnouncementDataModel
        {
            Content = response.Items.Select(item => new VersionAnnouncementContentModel
            {
                Id = item.Id,
                Title = item.Title,
                Detail = item.BodyMarkdown,
                Date = item.PublishedAt.ToLocalTime().ToString("yyyy-MM-dd"),
                Btn1 = _ToButton(item.Actions.ElementAtOrDefault(0)),
                Btn2 = _ToButton(item.Actions.ElementAtOrDefault(1))
            }).ToList()
        };
    }

    public List<Loading.LoaderBase> GetDownloadLoader(
        UpdateChannel channel,
        UpdateArch arch,
        string output)
    {
        var release = _GetRelease(_ToCoreChannel(channel), arch, false)
            ?? throw new InvalidOperationException("APIv3 当前没有可下载的更新");
        if (!string.Equals(release.AssetFormat, ApiV3AssetFormats.SingleFile, StringComparison.Ordinal))
            throw new InvalidOperationException($"Windows 更新包格式不受支持：{release.AssetFormat}");

        return
        [
            new Loading.LoaderTask<int, int>(
                Lang.Text("Update.Task.DownloadFile"),
                task =>
                {
                    var target = UpdateTargetDetector.DetectCurrent();
                    var progress = new Progress<double>(value => task.Progress = value);
                    var staged = new UpdateArtifactDownloader()
                        .DownloadAndStageAsync(
                            release,
                            target,
                            Path.Combine(LauncherPaths.Temp, "ApiV3Update"),
                            Basics.ExecutablePath,
                            progress,
                            task.AbortedToken)
                        .GetAwaiter()
                        .GetResult();
                    try
                    {
                        var directory = Path.GetDirectoryName(output);
                        if (!string.IsNullOrWhiteSpace(directory))
                            Directory.CreateDirectory(directory);
                        File.Copy(staged.StagedExecutablePath, output, true);
                    }
                    finally
                    {
                        _TryDeleteDirectory(staged.StagingRoot);
                    }
                })
        ];
    }

    private UpdateReleaseInfo? _GetRelease(
        PCL.Core.App.UpdateChannel channel,
        UpdateArch arch,
        bool force)
    {
        var key = (channel, arch);
        lock (_sync)
        {
            if (!force && _releases.TryGetValue(key, out var cached))
                return cached;
        }

        var target = UpdateTargetDetector.DetectCurrent();
        if ((arch == UpdateArch.Arm64 && target.Arch != "arm64")
            || (arch == UpdateArch.X64 && target.Arch != "x64"))
            throw new InvalidOperationException("当前进程架构与请求的更新架构不匹配");

        var result = _client
            .GetVerifiedManifestAsync(
                ApiV3Options.ToChannelSlug(channel),
                target.Platform,
                target.Arch,
                target.PackageFormat)
            .GetAwaiter()
            .GetResult();

        lock (_sync)
            _releases[key] = result.Release;
        return result.Release;
    }

    private static VersionDataModel _CreateCurrentVersion()
    {
        return new VersionDataModel
        {
            Source = "APIv3",
            VersionCode = LauncherCommon.VersionCode,
            VersionName = LauncherCommon.VersionBaseName,
            Sha256 = LauncherCommon.GetFileSha256(Basics.ExecutablePath) ?? string.Empty,
            Changelog = string.Empty
        };
    }

    private static PCL.Core.App.UpdateChannel _ToCoreChannel(UpdateChannel channel)
    {
        return channel switch
        {
            UpdateChannel.Beta => PCL.Core.App.UpdateChannel.Beta,
            _ => PCL.Core.App.UpdateChannel.Release
        };
    }

    private static UpdateArch _GetCurrentArch()
    {
        return SystemInfo.IsArm64System ? UpdateArch.Arm64 : UpdateArch.X64;
    }

    private static AnnouncementBtnInfoModel? _ToButton(ApiV3AnnouncementAction? action)
    {
        return action is null || !AnnouncementManager.IsSafeActionUrl(action.Url)
            ? null
            : new AnnouncementBtnInfoModel
            {
                Text = action.Label,
                Command = "OpenUrl",
                CommandParameter = action.Url
            };
    }

    private static void _TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // 更新已复制完成，暂存目录清理失败不应阻断安装流程。
        }
    }
}
