using CommunityToolkit.Mvvm.ComponentModel;
using FluentValidation;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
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
    private readonly Dictionary<(string ReleaseId, string Locale), Task<string?>> _notes = [];
    private bool _attached;
    private string? _changelogLocale;
    private string _changelogSummary = string.Empty;
    private bool _checking;

    private object?[] _descArgs = [];
    private string _descKey = "Setup.Update.Checking";
    private string? _descOverride;
    private object?[] _externalUpdateButtonArgs = [];
    private string? _externalUpdateButtonKey;
    private bool _hasStatusText;

    private UpdateReleaseInfo? _latestRelease;
    private RepositoryPackage? _package;

    private SystemRepositoryStatus? _repository;
    private UpdateSnapshot? _repositorySnapshot;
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
        (int)UpdateManager.EffectiveUpdateMode,
        0,
        3);

    [ObservableProperty] public partial string UpdateNameText { get; set; } = string.Empty;

    public string InstallProblem =>
        UpdateManager.Snapshot.Stage switch
        {
            UpdateStage.InvalidStaging => Lang.Text("Setup.Update.InvalidStaging"),
            UpdateStage.InstallFailed => Lang.Text("Setup.Update.InstallFailed"),
            _ => string.Empty
        };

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

    public string? LatestChangelog { get; private set; }

    public string UpdateButtonText =>
        _externalUpdateButtonKey is { } externalKey
            ? Lang.Text(externalKey, _externalUpdateButtonArgs)
            : _updateButtonState switch
            {
                UpdateButtonState.Progress => Lang.Text(
                    "Setup.Update.CancelProgress",
                    Lang.Number(_updateProgress, "P0")),
                UpdateButtonState.Verifying => Lang.Text("Setup.Update.Verifying"),
                UpdateButtonState.RestartInstall => Lang.Text("Setup.Update.RestartInstall"),
                UpdateButtonState.PackageManager => Lang.Text("Setup.Update.PackageManager"),
                _ => Lang.Text("Setup.Update.Install")
            };

    private UpdateButtonState DefaultActionButtonState =>
        UpdateManager.Target.IsPackageManaged
            ? UpdateButtonState.PackageManager
            : UpdateButtonState.Install;

    public bool ShowRepository => UpdateManager.Target.IsPackageManaged;

    public bool ShowCheckAgain =>
        !ShowRepository && UpdateManager.Target.InstallMode != UpdateInstallMode.Unsupported;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepositoryActionText))]
    public partial bool ShowRepositorySteps { get; set; }

    public string RepositoryCommand => _repository?.Command ?? string.Empty;
    public bool HasRepositoryAction => !string.IsNullOrEmpty(RepositoryCommand);
    public string RepositoryUrl => _package?.BaseUrl ?? string.Empty;

    public string RepositoryKeys =>
        _package is null
            ? string.Empty
            : string.Join(
                Environment.NewLine,
                _package.Fingerprints.Concat(_package.PackageFingerprints).Distinct());

    public string RepositoryTitle =>
        Lang.Text(
            "Setup.Update.Repository.Title",
            UpdateManager.Target.PackageFormat == "deb" ? "APT" : "RPM");

    public string RepositoryDescription =>
        _repositorySnapshot switch
        {
            { InspectingRepository: true } => Lang.Text("Setup.Update.Repository.Checking"),
            { Stage: UpdateStage.Checking } => Lang.Text("Setup.Update.Checking"),
            { Stage: UpdateStage.Failed } => Lang.Text("Setup.Update.Repository.CheckFailed"),
            { Stage: UpdateStage.Paused } => Lang.Text("Setup.Update.Paused"),
            { Stage: UpdateStage.Unsupported, RepositoryStatus: null } =>
                Lang.Text("Setup.Update.Repository.Unavailable"),
            { IsStale: true } => Lang.Text("Setup.Update.Repository.Stale"),
            { RepositoryStatus: null } or null => Lang.Text("Setup.Update.Repository.NotChecked"),
            _ => _repository?.Action switch
            {
                RepositoryAction.ManagedExternally => Lang.Text("Setup.Update.Repository.External"),
                RepositoryAction.Install => Lang.Text(
                    "Setup.Update.Repository.Install",
                    _repository.InstalledVersion,
                    _package?.PackageVersion),
                RepositoryAction.Current => Lang.Text(
                    "Setup.Update.Repository.Current",
                    ChannelName(_repository.ActiveChannel),
                    _repository.InstalledVersion),
                RepositoryAction.Restart => Lang.Text(
                    "Setup.Update.Repository.Restart",
                    _repository.InstalledVersion),
                RepositoryAction.Refresh => Lang.Text(
                    "Setup.Update.Repository.Refresh",
                    _package?.PackageVersion),
                RepositoryAction.SwitchChannel => Lang.Text(
                    "Setup.Update.Repository.Switch",
                    ChannelName(_repository.ActiveChannel),
                    ChannelName(_package?.Channel)),
                RepositoryAction.Configure when _repository.ActiveChannel is not null =>
                    Lang.Text("Setup.Update.Repository.Reconfigure"),
                RepositoryAction.Configure => Lang.Text("Setup.Update.Repository.Configure"),
                RepositoryAction.Unavailable => Lang.Text("Setup.Update.Repository.Unavailable"),
                _ => Lang.Text("Setup.Update.Repository.Unknown")
            }
        };

    public string RepositoryActionText =>
        ShowRepositorySteps
            ? Lang.Text("Setup.Update.Repository.Collapse")
            : _repository?.Action switch
            {
                RepositoryAction.Install => Lang.Text("Setup.Update.Repository.Update"),
                RepositoryAction.Refresh => Lang.Text("Setup.Update.Repository.Sync"),
                RepositoryAction.SwitchChannel => Lang.Text("Setup.Update.Repository.Change"),
                _ => Lang.Text("Setup.Update.Repository.Manage")
            };

    private static async Task<string?> LoadChangelogAsync(string releaseId, string locale)
    {
        try
        {
            return (await UpdateManager.Client.GetReleaseNotesAsync(releaseId, locale))
                .NotesMarkdown;
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Update", "读取更新日志失败");
            return null;
        }
    }

    private async Task<string?> GetChangelogAsync(string id, string locale)
    {
        var key = (id, locale);
        if (!_notes.TryGetValue(key, out var task))
        {
            task = LoadChangelogAsync(id, locale);
            _notes[key] = task;
        }

        var notes = await task;
        if (string.IsNullOrWhiteSpace(notes))
        {
            if (_notes.GetValueOrDefault(key) == task) _notes.Remove(key);
            return null;
        }

        return notes;
    }

    private void SetChangelog(string? content)
    {
        LatestChangelog = content;
        _changelogSummary = ExtractSummary(content);
        OnPropertyChanged(nameof(ChangelogText));
        OnPropertyChanged(nameof(LatestChangelog));
    }

    private async Task RefreshChangelogAsync()
    {
        var release = _latestRelease;
        var locale = LocalizationService.CurrentLanguage.Code;
        _changelogLocale = locale;
        if (release?.ReleaseId is not { Length: > 0 } id)
        {
            SetChangelog(release?.FallbackChangelog);
            return;
        }

        if (release.NotesLocale is { } original
            && !string.IsNullOrWhiteSpace(release.LocalizedNotesMarkdown))
            _notes[(id, original)] = Task.FromResult<string?>(release.LocalizedNotesMarkdown);
        if (release.NotesLocale == locale)
        {
            SetChangelog(release.EffectiveChangelog);
            return;
        }

        SetChangelog(release.FallbackChangelog);
        var notes = await GetChangelogAsync(id, locale);
        if (_attached && ReferenceEquals(_latestRelease, release) && _changelogLocale == locale)
            SetChangelog(notes ?? release.FallbackChangelog);
    }

    protected override void OnLanguageChanged()
    {
        if (_attached)
            _ = RefreshChangelogAsync();
        base.OnLanguageChanged();
    }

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
        _changelogLocale = null;
    }

    partial void OnShowUpdateCardChanged(bool value)
    {
        OnPropertyChanged(nameof(ChangelogText));
    }

    partial void OnUpdateModeIndexChanged(int value)
    {
        if (value >= 0 && UpdateManager.SupportsInAppUpdate)
            Config.Update.UpdateMode = (LauncherAutoUpdateBehavior)value;
    }

    public void Reload()
    {
        CurrentVersionText = $"PCL CE {VersionNameFormat(LauncherCommon.VersionBaseName)}";
        UpdateModeIndex = Math.Clamp((int)UpdateManager.EffectiveUpdateMode, 0, 3);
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
            var snapshot = await UpdateManager.CheckForUpdateAsync(ApiV3Options.SelectedChannel);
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
        if (UpdateManager.IsDownloading)
        {
            UpdateManager.Engine.CancelDownload();
            return;
        }

        if (UpdateManager.Snapshot.Stage == UpdateStage.ManualInstall)
        {
            var dialog = await Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = UpdateNameText,
                    Content = Lang.Text("Setup.Update.Mac.Description"),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Setup.Update.Mac.Download")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel")))
                });
            if (dialog.Button != 1
                || UpdateManager.Snapshot.Stage != UpdateStage.ManualInstall) return;
        }

        var target = UpdateManager.Target;
        if (target.IsPackageManaged)
        {
            ShowRepositorySteps = HasRepositoryAction;
            return;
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

        if (!target.SupportsInAppSelfUpdate) return;

        if (UpdateManager.IsUpdateWaitingRestart || UpdateManager.Snapshot.CanRetryInstall)
        {
            await UpdateManager.ApplyPendingUpdateAndExitAsync(true);
            return;
        }

        UpdateButtonEnabled = false;
        var snapshot = await UpdateManager.DownloadAndStageAsync();
        ApplySnapshot(snapshot, true);
    }

    public async Task ShowChangelogAsync(bool currentVersion = false)
    {
        ChangelogDetailEnabled = false;
        try
        {
            var releaseId = currentVersion
                ? Basics.Metadata.Version.ReleaseId
                : _latestRelease?.ReleaseId;
            var locale = LocalizationService.CurrentLanguage.Code;
            var content = releaseId is { Length: > 0 }
                ? await GetChangelogAsync(releaseId, locale)
                : null;
            if (LocalizationService.CurrentLanguage.Code != locale) return;
            if (!currentVersion
                || (_latestRelease?.VersionName == Basics.VersionName
                    && (string.IsNullOrEmpty(releaseId) || _latestRelease.ReleaseId == releaseId)))
                content ??= LatestChangelog;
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

    public Task ShowCurrentChangelogAsync()
    {
        return ShowChangelogAsync(true);
    }

    /// <summary>切换更新通道；返回 false 表示用户取消，调用方需要把下拉恢复原值。</summary>
    public async Task<bool> ChangeChannelAsync(UpdateChannel channel)
    {
        if (_checking || UpdateManager.IsDownloading) return false;
        ChannelEnabled = false;
        try
        {
            switch (channel)
            {
                case UpdateChannel.Beta:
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

                case UpdateChannel.Nightly:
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
                    var validator = new InlineValidator<string>();
                    validator
                        .RuleFor(text => text)
                        .Equal(confirmText, StringComparer.Ordinal)
                        .WithMessage(Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.WrongInput"));
                    var input = await Dialog.ShowAsync(
                        new InputDialogRequest
                        {
                            Title = Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Title"),
                            Content = Lang.Text(
                                "Setup.Update.Channel.Dev.FinalConfirm.Message",
                                confirmText),
                            ValidateRules = [validator],
                            Buttons = DialogButtons.From(
                                DialogButton.Create(
                                    Lang.Text("Setup.Update.Channel.Dev.FinalConfirm.Submit")),
                                DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                            IsWarn = true,
                            HighLight = false
                        });
                    if (!input.IsConfirmed || input.InputText != confirmText) return false;

                    break;
                }
            }

            var engine = UpdateManager.Engine;
            var previous = engine.Channel;
            engine.SetChannel(channel);
            if (Config.Update.UpdateChannelConfig.SetValue(channel, forceNewValue: true))
                return true;

            engine.SetChannel(previous);
            return false;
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
        ApplyRepository(snapshot);
        OnPropertyChanged(nameof(InstallProblem));
        ChannelEnabled = !_checking
            && snapshot.Stage is not
                (UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Verifying);
        if (!ReferenceEquals(_latestRelease, snapshot.Release)
            || _changelogLocale != LocalizationService.CurrentLanguage.Code)
        {
            _latestRelease = snapshot.Release;
            UpdateNameText = _latestRelease is null
                ? string.Empty
                : "PCL CE " + VersionNameFormat(_latestRelease.VersionName);
            _ = RefreshChangelogAsync();
        }

        switch (snapshot.Stage)
        {
            case UpdateStage.Checking:
            {
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText("Setup.Update.Checking");
                break;
            }

            case UpdateStage.UpToDate:
            {
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText("Setup.Update.Latest");
                break;
            }

            case UpdateStage.Paused:
            {
                ShowUpdateCard = false;
                ShowCheckCard = true;
                if (!string.IsNullOrWhiteSpace(snapshot.Error))
                    SetStatusText("Setup.Update.PausedWithReason", snapshot.Error);
                else
                    SetStatusText("Setup.Update.Paused");
                break;
            }

            case UpdateStage.ManualInstall:
            {
                ShowUpdateCard = snapshot.ManualInstaller is not null;
                ShowCheckCard = !ShowUpdateCard;
                if (ShowUpdateCard)
                {
                    SetExternalUpdateButtonText("Setup.Update.Mac.Download");
                    UpdateButtonEnabled = true;
                    if (showFailureHint && snapshot.Error is not null)
                        HintService.Show(Hints.Error(snapshot.Error));
                }
                else
                {
                    SetStatusText("Setup.Update.Mac.Unavailable");
                }

                break;
            }

            case UpdateStage.Idle:
            {
                if (!ShowUpdateCard) break;
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText("Setup.Update.RecheckBeforeInstall");
                break;
            }

            case UpdateStage.InvalidStaging:
            case UpdateStage.InstallFailed:
            {
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetExternalUpdateButtonText(
                    snapshot.Stage == UpdateStage.InvalidStaging
                        ? "Setup.Update.DownloadAgain"
                        : "Setup.Update.RetryInstall");
                UpdateButtonEnabled = true;
                break;
            }

            case UpdateStage.UpdateAvailable:
            case UpdateStage.PackageManagerUpdateAvailable:
            {
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateButtonState(DefaultActionButtonState);
                UpdateButtonEnabled = true;
                break;
            }

            case UpdateStage.Downloading:
            {
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateProgress(snapshot.Progress);
                UpdateButtonEnabled = true;
                break;
            }

            case UpdateStage.Verifying:
            {
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateButtonState(UpdateButtonState.Verifying);
                UpdateButtonEnabled = false;
                break;
            }

            case UpdateStage.ReadyToInstall:
            {
                ShowUpdateCard = true;
                ShowCheckCard = false;
                SetUpdateButtonState(UpdateButtonState.RestartInstall);
                UpdateButtonEnabled = true;
                break;
            }

            case UpdateStage.ReadOnlyLocation:
            {
                ShowUpdateCard = false;
                ShowCheckCard = true;
                SetStatusText(
                    snapshot.Target?.InstallMode == UpdateInstallMode.MacAppBundle
                        ? "Setup.Update.Mac.Move"
                        : "Setup.Update.ReadOnly");
                break;
            }

            case UpdateStage.Unsupported:
            {
                ShowUpdateCard = false;
                ShowCheckCard = true;
                if (snapshot.Target is { IsPackageManaged: true } target)
                    SetStatusText(
                        "Setup.Update.PackageManager.Unavailable",
                        target.PackageFormat.ToUpperInvariant(),
                        target.Arch);
                else
                    SetStatusText(
                        UpdateManager.Target.InstallMode == UpdateInstallMode.Unsupported
                            ? "Setup.Update.ManualOnly"
                            : "Setup.Update.Unsupported");
                break;
            }

            case UpdateStage.Failed:
            {
                if (showFailureHint && !ShowRepository)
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
    }

    private static string ChannelName(string? slug)
    {
        return slug switch
        {
            "stable" => Lang.Text("Setup.Update.Repository.Release"),
            "beta" => Lang.Text("Setup.Update.Repository.Beta"),
            "nightly" => Lang.Text("Setup.Update.Repository.Nightly"),
            _ => Lang.Text("Setup.Update.Repository.None")
        };
    }

    private void ApplyRepository(UpdateSnapshot snapshot)
    {
        if (!ShowRepository) return;
        _repositorySnapshot = snapshot;
        CheckAgainEnabled = !snapshot.IsBusy;
        _repository = snapshot.RepositoryStatus;
        _package = snapshot.Release?.RepositoryPackages?.SingleOrDefault(pkg =>
            pkg.Repository == (snapshot.Target?.PackageFormat == "deb" ? "apt" : "rpm"));
        if (!HasRepositoryAction) ShowRepositorySteps = false;
        OnPropertyChanged(nameof(RepositoryDescription));
        OnPropertyChanged(nameof(RepositoryActionText));
        OnPropertyChanged(nameof(HasRepositoryAction));
        OnPropertyChanged(nameof(RepositoryCommand));
        OnPropertyChanged(nameof(RepositoryUrl));
        OnPropertyChanged(nameof(RepositoryKeys));
    }

    public async Task CopyRepositoryCommandAsync()
    {
        if (_repository is not { Command: { } command } status || _package is null)
            return;

        if (status.MayDowngrade)
        {
            var result = await Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Setup.Update.PackageManager.Title"),
                    Content = Lang.Text(
                        "Setup.Update.Repository.Downgrade",
                        status.InstalledVersion,
                        _package.PackageVersion),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Setup.Update.PackageManager.CopyCommand")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                    IsWarn = true
                });
            if (result.Button != 1) return;
        }

        if (!ReferenceEquals(status, UpdateManager.Snapshot.RepositoryStatus))
            return;

        try
        {
            var clipboard = ApplicationRuntime.GetRequiredService<IClipboardService>();
            await clipboard.SetTextAsync(command);
            HintService.Show(Hints.Success(Lang.Text("Setup.Update.Repository.Copied")));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Update.PackageManager.CopyFailed"),
                LauncherLogLevel.Hint);
        }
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
        str = str.TrimStart('v', 'V');
        if (!str.Contains('-') || ApiV3Options.InstalledChannel(str) == UpdateChannel.Nightly)
            return str;
        var add = str.AfterLast("-");
        str = str.BeforeLast("-");
        add = add.Replace(".", " ").Replace("beta", "Beta").Replace("rc", "RC");
        return $"{str} {add}";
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
        PackageManager,
        Verifying,
        RestartInstall,
        Progress
    }
}
