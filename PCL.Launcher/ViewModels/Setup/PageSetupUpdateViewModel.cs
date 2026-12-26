using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.Updates;
using PCL.Core.ViewModel;
using PCL.Text;

namespace PCL;

/// <summary>设置页面中「更新」页的视图模型（基于 APIv3）。</summary>
public partial class PageSetupUpdateViewModel : ViewModelBase
{
    private bool _attached;
    private string _changelogSummary = string.Empty;
    private bool _checking;

    private object?[] _descArgs = [];
    private string _descKey = "Setup.Update.Checking";
    private string? _descOverride;
    private object?[] _externalUpdateButtonArgs = [];
    private string? _externalUpdateButtonKey;
    private bool _hasStatusText;

    private UpdateReleaseInfo? _latestRelease;
    private UpdateButtonState _updateButtonState = UpdateButtonState.Install;
    private double _updateProgress;

    [ObservableProperty] public partial bool ChangelogDetailEnabled { get; set; } = true;

    [ObservableProperty] public partial bool ChannelEnabled { get; set; } = true;

    [ObservableProperty] public partial bool CheckAgainEnabled { get; set; } = true;

    [ObservableProperty] public partial string CurrentVersionText { get; set; } = string.Empty;

    [ObservableProperty] public partial bool ShowCheckCard { get; set; }

    [ObservableProperty] public partial bool ShowUpdateCard { get; set; }

    [ObservableProperty] public partial bool UpdateButtonEnabled { get; set; } = true;

    [ObservableProperty]
    public partial int UpdateModeIndex { get; set; } = Math.Clamp(
        (int)Config.Update.UpdateMode,
        0,
        3);

    [ObservableProperty] public partial string UpdateNameText { get; set; } = string.Empty;

    public string ChangelogText =>
        !ShowUpdateCard
            ? Lang.Text("Setup.Update.Changelog.Placeholder")
            : string.IsNullOrWhiteSpace(_changelogSummary)
                ? Lang.Text("Setup.Update.Changelog.Empty")
                : _changelogSummary;

    public string CurrentDescText =>
        !string.IsNullOrWhiteSpace(_descOverride)
            ? _descOverride
            : _hasStatusText
                ? Lang.Text(_descKey, _descArgs)
                : string.Empty;

    public string? LatestChangelog => _latestRelease?.EffectiveChangelog;

    public string UpdateButtonText =>
        _externalUpdateButtonKey is { } externalKey
            ? Lang.Text(externalKey, _externalUpdateButtonArgs)
            : _updateButtonState switch
            {
                UpdateButtonState.Progress => Lang.Number(_updateProgress, "P2"),
                UpdateButtonState.Verifying => Lang.Text("Setup.Update.Verifying"),
                UpdateButtonState.RestartInstall => Lang.Text("Setup.Update.RestartInstall"),
                UpdateButtonState.PackageManager => Lang.Text("Setup.Update.PackageManager"),
                UpdateButtonState.OpenDownload => Lang.Text("Setup.Update.OpenDownload"),
                _ => Lang.Text("Setup.Update.Install")
            };

    private static UpdateButtonState DefaultActionButtonState =>
        UpdateManager.Target.InstallMode switch
        {
            UpdateInstallMode.PackageManagerOnly => UpdateButtonState.PackageManager,
            UpdateInstallMode.SingleFile
                or UpdateInstallMode.Directory
                or UpdateInstallMode.MacAppBundle
                => UpdateButtonState.Install,
            _ => UpdateButtonState.OpenDownload
        };

    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        UpdateManager.SnapshotChanged += OnSnapshotChanged;
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        UpdateManager.SnapshotChanged -= OnSnapshotChanged;
    }

    partial void OnShowUpdateCardChanged(bool value)
    {
        OnPropertyChanged(nameof(ChangelogText));
    }

    partial void OnUpdateModeIndexChanged(int value)
    {
        if (value >= 0) Config.Update.UpdateMode = (LauncherAutoUpdateBehavior)value;
    }

    public void Reload()
    {
        CurrentVersionText = $"PCL CE {VersionNameFormat(LauncherCommon.VersionBaseName)}";
        UpdateModeIndex = Math.Clamp((int)Config.Update.UpdateMode, 0, 3);
        SetUpdateButtonState(DefaultActionButtonState);
        UpdateButtonEnabled = true;
    }

    public void SyncFromCurrentSnapshot()
    {
        ApplySnapshot(UpdateManager.Snapshot, false);
    }

    public async Task CheckUpdateAsync()
    {
        if (_checking) return;
        _checking = true;
        ChannelEnabled = false;
        ShowUpdateCard = false;
        ShowCheckCard = true;
        SetStatusText("Setup.Update.Checking");
        CheckAgainEnabled = false;
        try
        {
            var snapshot = await UpdateManager.CheckForUpdateAsync(Config.Update.UpdateChannel);
            ApplySnapshot(snapshot, true);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Update.Error.NetworkFailed"),
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Setup.Update.Error.NetworkFailed"));
            SetStatusText("Setup.Update.CheckFailed");
        }
        finally
        {
            _checking = false;
            ChannelEnabled = !UpdateManager.IsDownloading;
            CheckAgainEnabled = true;
        }
    }

    /// <summary>点击安装：等待重启时直接重启安装，否则按平台更新模式触发下载或外部引导。</summary>
    public async Task StartUpdateAsync()
    {
        var target = UpdateManager.Target;

        switch (target.InstallMode)
        {
            case UpdateInstallMode.PackageManagerOnly:
                await ShowPackageManagerGuidanceAsync();
                return;

            case UpdateInstallMode.ExternalSparkle:
            {
                var sparkle = ApplicationRuntime.GetService<IMacOsExternalUpdater>();
                if (sparkle is { IsAvailable: true })
                {
                    await sparkle.CheckForUpdatesAsync();
                    return;
                }

                OpenReleasesPage(_latestRelease?.VersionName);
                return;
            }
        }

        if (target.IsAppTranslocated)
        {
            await Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Setup.Update.AppTranslocated.Title"),
                    Content = Lang.Text("Setup.Update.AppTranslocated.Message"),
                    Buttons = DialogButtons.Ok,
                    IsWarn = true
                });
            return;
        }

        if (!target.SupportsInAppSelfUpdate)
        {
            OpenReleasesPage(_latestRelease?.VersionName);
            return;
        }

        if (UpdateManager.IsUpdateWaitingRestart)
        {
            UpdateManager.ApplyPendingUpdateAndExit(true);
            return;
        }

        UpdateButtonEnabled = false;
        var snapshot = await UpdateManager.DownloadAndStageAsync();
        ApplySnapshot(snapshot, true);
    }

    public async Task ShowChangelogAsync()
    {
        ChangelogDetailEnabled = false;
        try
        {
            var content = _latestRelease?.EffectiveChangelog;
            if (string.IsNullOrWhiteSpace(content))
            {
                await Dialog.ShowAsync(
                    new TextDialogRequest
                    {
                        Title = Lang.Text("Setup.Update.Changelog.Title"),
                        Content = Lang.Text("Setup.Update.Changelog.Unavailable"),
                        Buttons = DialogButtons.Ok
                    });
                return;
            }

            await Dialog.ShowAsync(
                new MarkdownDialogRequest
                {
                    Title = Lang.Text("Setup.Update.Changelog.Title"),
                    Content = content,
                    Buttons = DialogButtons.Ok
                });
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "查看更新日志失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }
        finally
        {
            ChangelogDetailEnabled = true;
        }
    }

    public static void OpenReleasesPage(string? versionName = null)
    {
        var tag = string.IsNullOrWhiteSpace(versionName)
            ? LauncherCommon.VersionBaseName
            : versionName.TrimStart('v', 'V');
        Basics.OpenPath($"https://github.com/PCL-Community/PCL-CE/releases/tag/v{tag}");
    }

    /// <summary>切换更新通道；返回 false 表示用户取消，调用方需要把下拉恢复原值。</summary>
    public async Task<bool> ChangeChannelAsync(int index)
    {
        if (_checking || UpdateManager.IsDownloading) return false;
        ChannelEnabled = false;
        try
        {
            switch (index)
            {
                case 1:
                {
                    var result = await Dialog.ShowAsync(
                        new TextDialogRequest
                        {
                            Title = Lang.Text("Setup.Update.Channel.Common.Warning.Title"),
                            Content = Lang.Text("Setup.Update.Channel.Beta.Warning.Message"),
                            Buttons = DialogButtons.From(
                                DialogButton.Create(
                                    Lang.Text("Setup.Update.Channel.Common.Warning.Confirm")),
                                DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                            IsWarn = true
                        });
                    if (result.Button != 1) return false;
                    break;
                }
                case 2:
                {
                    var warn = await Dialog.ShowAsync(
                        new TextDialogRequest
                        {
                            Title = Lang.Text("Setup.Update.Channel.Common.Warning.Title"),
                            Content = Lang.Text("Setup.Update.Channel.Dev.Warning.Message"),
                            Buttons = DialogButtons.From(
                                DialogButton.Create(
                                    Lang.Text("Setup.Update.Channel.Common.Warning.Confirm")),
                                DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                            IsWarn = true
                        });
                    if (warn.Button != 1) return false;

                    var confirmText = Lang.Text(
                        "Setup.Update.Channel.Dev.FinalConfirm.ExpectedInput");
                    var input = await Dialog.ShowAsync(
                        new InputDialogRequest
                        {
                            Title = Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Title"),
                            Content = Lang.Text(
                                "Setup.Update.Channel.Dev.FinalConfirm.Message",
                                confirmText),
                            Buttons = DialogButtons.From(
                                DialogButton.Create(
                                    Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Submit")),
                                DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                            IsWarn = true,
                            HighLight = false
                        });
                    if (!input.IsConfirmed || input.InputText != confirmText)
                    {
                        if (input.IsConfirmed)
                            HintService.Show(
                                Hints.Info(
                                    Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.WrongInput")));
                        return false;
                    }

                    break;
                }
            }

            Config.Update.UpdateChannel = (UpdateChannel)index;
            return true;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "切换更新通道失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
            return false;
        }
        finally
        {
            ChannelEnabled = true;
        }
    }

    private void OnSnapshotChanged(object? sender, UpdateSnapshot snapshot)
    {
        LauncherCommon.RunInUi(() =>
        {
            if (_attached && ReferenceEquals(snapshot, UpdateManager.Snapshot))
                ApplySnapshot(snapshot, false);
        });
    }

    private void ApplySnapshot(UpdateSnapshot snapshot, bool showFailureHint)
    {
        ChannelEnabled = !_checking
            && snapshot.Stage is not
                (UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Verifying);
        if (!ReferenceEquals(_latestRelease, snapshot.Release))
        {
            _latestRelease = snapshot.Release;
            UpdateNameText = _latestRelease is null
                ? string.Empty
                : "PCL CE " + VersionNameFormat(_latestRelease.VersionName);
            _changelogSummary = ExtractSummary(_latestRelease?.EffectiveChangelog);
            OnPropertyChanged(nameof(ChangelogText));
            OnPropertyChanged(nameof(LatestChangelog));
        }

        switch (snapshot.Stage)
        {
            case UpdateStage.Checking:
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText("Setup.Update.Checking");
                break;

            case UpdateStage.UpToDate:
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText("Setup.Update.Latest");
                break;

            case UpdateStage.Paused:
                ShowUpdateCard = false;
                ShowCheckCard = true;
                if (!string.IsNullOrWhiteSpace(snapshot.Error))
                    SetStatusText("Setup.Update.PausedWithReason", snapshot.Error);
                else
                    SetStatusText("Setup.Update.Paused");
                break;

            case UpdateStage.UpdateAvailable:
            case UpdateStage.PackageManagerUpdateAvailable:
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateButtonState(DefaultActionButtonState);
                UpdateButtonEnabled = true;
                break;

            case UpdateStage.Downloading:
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateProgress(snapshot.Progress);
                UpdateButtonEnabled = false;
                break;

            case UpdateStage.Verifying:
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateButtonState(UpdateButtonState.Verifying);
                UpdateButtonEnabled = false;
                break;

            case UpdateStage.ReadyToInstall:
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateButtonState(UpdateButtonState.RestartInstall);
                UpdateButtonEnabled = true;
                break;

            case UpdateStage.Unsupported:
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText("Setup.Update.Unsupported");
                break;

            case UpdateStage.Failed:
                if (showFailureHint)
                {
                    var message = string.IsNullOrWhiteSpace(snapshot.Error)
                        ? Lang.Text("Setup.Update.Error.NetworkFailed")
                        : snapshot.Error;
                    HintService.Show(Hints.Error(message));
                }

                if (_latestRelease is not null && ShowUpdateCard)
                {
                    SetUpdateButtonState(DefaultActionButtonState);
                    UpdateButtonEnabled = true;
                }
                else
                {
                    ShowUpdateCard = false;
                    ShowCheckCard = true;
                    SetStatusText("Setup.Update.CheckFailed");
                }

                break;
        }
    }

    private async Task ShowPackageManagerGuidanceAsync()
    {
        var packageFormat = string.IsNullOrWhiteSpace(UpdateManager.Target.PackageFormat)
            ? "package"
            : UpdateManager.Target.PackageFormat;
        var version = _latestRelease?.VersionName ?? string.Empty;
        var result = await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Setup.Update.PackageManager.Title"),
                Content = Lang.Text("Setup.Update.PackageManager.Message", version, packageFormat),
                Buttons = DialogButtons.From(
                    DialogButton.Create(Lang.Text("Setup.Update.OpenDownload")),
                    DialogButton.Create(Lang.Text("Common.Action.Cancel")))
            });
        if (result.Button == 1)
            OpenReleasesPage(_latestRelease?.VersionName);
    }

    private void SetStatusText(string key, params object?[] args)
    {
        _descOverride = null;
        _descKey = key;
        _descArgs = args;
        _hasStatusText = true;
        OnPropertyChanged(nameof(CurrentDescText));
    }

    public void SetExternalUpdateButtonText(string textKey, params object?[] args)
    {
        _externalUpdateButtonKey = textKey;
        _externalUpdateButtonArgs = args;
        OnPropertyChanged(nameof(UpdateButtonText));
    }

    private void SetUpdateButtonState(UpdateButtonState state)
    {
        _externalUpdateButtonKey = null;
        _updateButtonState = state;
        OnPropertyChanged(nameof(UpdateButtonText));
    }

    private void SetUpdateProgress(double progress)
    {
        _externalUpdateButtonKey = null;
        _updateButtonState = UpdateButtonState.Progress;
        _updateProgress = Math.Clamp(progress, 0.0, 1.0);
        OnPropertyChanged(nameof(UpdateButtonText));
    }

    public static string VersionNameFormat(string str)
    {
        str = str.Replace("v", "");
        if (!str.Contains('-'))
            return str;
        var add = str.AfterLast("-");
        str = str.BeforeLast("-");
        return $"{str} {add.Replace(".", " ").Replace("beta", "Beta").Replace("rc", "RC")}";
    }

    private static string ExtractSummary(string? changelog)
    {
        if (string.IsNullOrWhiteSpace(changelog)) return string.Empty;
        const string startTag = "<summary>";
        const string endTag = "</summary>";
        var start = changelog.IndexOf(startTag, StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            start += startTag.Length;
            var end = changelog.IndexOf(endTag, start, StringComparison.OrdinalIgnoreCase);
            if (end >= 0)
                return changelog[start..end].Trim();
        }

        var lines = changelog
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var summaryLines = new List<string>(4);
        foreach (var line in lines)
        {
            var cleaned = line.TrimStart('#', ' ');
            if (string.IsNullOrWhiteSpace(cleaned))
                continue;
            summaryLines.Add(cleaned);
            if (summaryLines.Count >= 4)
                break;
        }

        var summary = string.Join('\n', summaryLines);
        return summary.Length > 240 ? summary[..240].TrimEnd() + "…" : summary;
    }

    private enum UpdateButtonState
    {
        Install,
        OpenDownload,
        PackageManager,
        Verifying,
        RestartInstall,
        Progress
    }
}