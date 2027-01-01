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
    private readonly Dictionary<(string ReleaseId, string Locale), Task<ApiV3ReleaseNotesResponse?>> _notes = [];
    private bool _attached;
    private bool _checking;
    private string? _changelogLocale;
    private string? _externalUpdateButtonKey;
    private object?[] _externalUpdateButtonArgs = [];
    private UpdateSnapshot _snapshot = new(UpdateStage.Checking);
    private UpdateSnapshot? _previousResult;
    private int _notesRevision;
    private int _copyRevision;
    private CancellationTokenSource? _repositoryDialog;
    private UpdateSnapshot DisplayedSnapshot => _previousResult ?? _snapshot;
    private UpdateReleaseInfo? DisplayedRelease => SelectRelease(DisplayedSnapshot);
    private RepositoryPackage? _package;
    private SystemRepositoryStatus? Repository => DisplayedSnapshot.RepositoryStatus;
    private UpdateTarget Target => _snapshot.Target ?? UpdateManager.Target;
    public string? PackageManager => Target.PackageFormat switch
    {
        "deb" => "APT",
        "rpm" => "RPM",
        _ => null
    };
    public string VersionText => $"PCL CE {VersionNameFormat(DisplayedRelease?.VersionName ?? LauncherCommon.VersionBaseName)}";

    internal static UpdateReleaseInfo? SelectRelease(UpdateSnapshot snapshot) =>
        snapshot.Stage switch
        {
            UpdateStage.UpdateAvailable or UpdateStage.PackageManagerUpdateAvailable
                or UpdateStage.ManualInstall or UpdateStage.ReadOnlyLocation or UpdateStage.Downloading
                or UpdateStage.Verifying or UpdateStage.ReadyToInstall or UpdateStage.Failed
                or UpdateStage.InvalidStaging or UpdateStage.InstallFailed => snapshot.Release,
            UpdateStage.Unsupported => snapshot.UnavailableRelease,
            UpdateStage.UpToDate when snapshot.RepositoryStatus?.Action is RepositoryAction.Install
                or RepositoryAction.Restart => snapshot.Release,
            _ => null
        };

    [ObservableProperty] public partial bool ChannelEnabled { get; set; } = true;
    [ObservableProperty] public partial bool UpdateButtonEnabled { get; set; } = true;
    private static int ModeOffset => UpdateManager.SupportsInAppUpdate ? 0 : 2;

    [ObservableProperty]
    public partial int UpdateModeIndex { get; set; } = (int)UpdateManager.EffectiveUpdateMode - ModeOffset;

    public bool ShowProgress => _snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying;
    public double Progress => Math.Clamp(_snapshot.Progress, 0d, 1d);

    private bool ShowInstall =>
        !Target.IsPackageManaged && DisplayedSnapshot.Release is not null
        && DisplayedSnapshot switch
        {
            { Stage: UpdateStage.ManualInstall } => DisplayedSnapshot.ManualInstaller is not null,
            { Stage: UpdateStage.InstallFailed } => DisplayedSnapshot.CanRetryInstall,
            { Stage: UpdateStage.Failed } => Target.SupportsInAppSelfUpdate,
            _ => DisplayedSnapshot.Stage is UpdateStage.UpdateAvailable or UpdateStage.Downloading
                or UpdateStage.Verifying or UpdateStage.ReadyToInstall or UpdateStage.InvalidStaging
        };

    public bool ShowInstallAction => ShowInstall && _snapshot.Stage != UpdateStage.Verifying;

    public bool ShowCheckAgain => !ShowInstall && !ShowRecheckLink && !RestartRequired
        && !ShowProgress && Target.InstallMode != UpdateInstallMode.Unsupported;

    public bool ShowRecheckLink => HasRepositoryAction
        || DisplayedSnapshot.Stage is UpdateStage.UpdateAvailable or UpdateStage.ManualInstall && ShowInstall;

    public string CheckAgainText => DisplayedSnapshot.Stage == UpdateStage.Failed
        || Repository?.Action == RepositoryAction.Unknown
        ? Lang.Text("Setup.Update.ButtonText.Retry")
        : Lang.Text("Setup.Update.ButtonText.CheckAgain");

    public bool CheckAgainEnabled => !_checking && !_snapshot.IsBusy;

    public string StatusText => _snapshot switch
    {
        { InspectingRepository: true } => Lang.Text("Setup.Update.StatusText.Repository.Checking", PackageManager),
        { Stage: UpdateStage.Checking } => Lang.Text("Setup.Update.StatusText.Checking"),
        { Stage: UpdateStage.Idle } => Lang.Text("Setup.Update.StatusText.RecheckBeforeInstall"),
        { Stage: UpdateStage.Paused } => string.IsNullOrWhiteSpace(_snapshot.Error)
            ? Lang.Text("Setup.Update.StatusText.Paused")
            : Lang.Text("Setup.Update.StatusText.PausedWithReason", _snapshot.Error),
        { Stage: UpdateStage.Failed } => ShowInstall
            ? DownloadError
            : Lang.Text("Setup.Update.StatusText.CheckFailed"),
        { Stage: UpdateStage.ReadOnlyLocation } => Target.InstallMode == UpdateInstallMode.MacAppBundle
            ? Lang.Text("Setup.Update.StatusText.Mac.Move")
            : Lang.Text("Setup.Update.StatusText.ReadOnly"),
        _ when Target.IsPackageManaged => RepositoryStatusText,
        { Stage: UpdateStage.UpToDate } => Lang.Text("Setup.Update.StatusText.Latest"),
        { Stage: UpdateStage.ManualInstall, ManualInstaller: null } => Lang.Text("Setup.Update.StatusText.Mac.Unavailable"),
        { Stage: UpdateStage.ManualInstall, Error: not null } =>
            DownloadError,
        { Stage: UpdateStage.ManualInstall } => Lang.Text("Setup.Update.StatusText.Mac.Available"),
        { Stage: UpdateStage.Downloading } => Lang.Text(
            "Setup.Update.StatusText.Downloading", Lang.Number(Progress, "P0")),
        { Stage: UpdateStage.Verifying } => Lang.Text("Setup.Update.StatusText.Verifying"),
        { Stage: UpdateStage.ReadyToInstall } => Lang.Text("Setup.Update.StatusText.Ready"),
        { Stage: UpdateStage.InvalidStaging } => Lang.Text("Setup.Update.StatusText.InvalidStaging"),
        { Stage: UpdateStage.InstallFailed } => Lang.Text("Setup.Update.StatusText.InstallFailed"),
        { Stage: UpdateStage.Unsupported } => Target.InstallMode == UpdateInstallMode.Unsupported
            ? Lang.Text("Setup.Update.StatusText.ManualOnly")
            : Lang.Text("Setup.Update.StatusText.Unsupported"),
        _ => Lang.Text("Setup.Update.StatusText.Available")
    };

    private string DownloadError => _snapshot.VerificationFailed
        ? Lang.Text("Setup.Update.StatusText.VerificationFailed")
        : Lang.Text("Setup.Update.StatusText.DownloadFailed");

    public string UpdateButtonText =>
        _externalUpdateButtonKey is { } key
            ? Lang.Text(key, _externalUpdateButtonArgs)
            : DisplayedSnapshot.Stage switch
            {
                UpdateStage.Downloading => Lang.Text("Setup.Update.ButtonText.CancelDownload"),
                UpdateStage.Verifying => Lang.Text("Setup.Update.ButtonText.Install"),
                UpdateStage.ReadyToInstall => Lang.Text("Setup.Update.ButtonText.RestartInstall"),
                UpdateStage.ManualInstall => Lang.Text("Setup.Update.ButtonText.Mac.Download"),
                UpdateStage.InvalidStaging or UpdateStage.Failed => Lang.Text("Setup.Update.ButtonText.DownloadAgain"),
                UpdateStage.InstallFailed => Lang.Text("Setup.Update.ButtonText.RetryInstall"),
                _ => Lang.Text("Setup.Update.ButtonText.Install")
            };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyCommandText))]
    public partial bool CommandCopied { get; private set; }

    public string CopyCommandText => CommandCopied
        ? Lang.Text("Setup.Update.ButtonText.Repository.Copied")
        : Lang.Text(ConfirmDowngrade ? "Setup.Update.ButtonText.Repository.ConfirmDowngrade" : "Setup.Update.ButtonText.Repository.CopyCommand");

    private static bool IsRepositoryStale(UpdateSnapshot snapshot) =>
        snapshot.IsStale || snapshot.Release?.ExpiresAt <= DateTimeOffset.UtcNow;

    internal void CheckRepositoryExpiry()
    {
        if (_attached && !DisplayedSnapshot.IsStale && IsRepositoryStale(DisplayedSnapshot))
            ApplySnapshot(_snapshot with { IsStale = true });
    }

    public bool ShowRepositoryInfo => _package is not null && !IsRepositoryStale(DisplayedSnapshot)
        && DisplayedSnapshot.Stage is UpdateStage.UpToDate or UpdateStage.PackageManagerUpdateAvailable;

    internal static bool HasCommand(UpdateSnapshot snapshot) =>
        !IsRepositoryStale(snapshot) && snapshot is
        {
            InspectingRepository: false,
            Stage: UpdateStage.PackageManagerUpdateAvailable or UpdateStage.UpToDate,
            RepositoryStatus: { Action: RepositoryAction.Install or RepositoryAction.Refresh
                or RepositoryAction.SwitchChannel or RepositoryAction.Configure, Command: { } command }
        } && !string.IsNullOrWhiteSpace(command);

    private bool HasRepositoryAction => ShowRepositoryInfo && HasCommand(DisplayedSnapshot);
    public bool RestartRequired => ShowRepositoryInfo && Repository?.Action == RepositoryAction.Restart;
    public bool ConfirmDowngrade => HasRepositoryAction && Repository!.MayDowngrade;
    public bool ShowCommand => HasRepositoryAction && !ConfirmDowngrade;
    public string RepositoryCommand => ShowCommand ? Repository!.Command! : string.Empty;
    public string RepositoryTitle => Lang.Text("Setup.Update.Repository.Title", PackageManager);
    public bool ShowTools => ShowChangelog || ShowRecheckLink || ShowRepositoryInfo;

    private string RepositoryStatusText => _snapshot switch
    {
        _ when IsRepositoryStale(_snapshot) => Lang.Text("Setup.Update.StatusText.Repository.Stale"),
        { Stage: UpdateStage.Unsupported } => Lang.Text(
            "Setup.Update.StatusText.PackageManager.Unavailable", ChannelName(ApiV3Options.ToChannelSlug(_snapshot.Channel)), Target.Arch),
        _ => Repository?.Action switch
        {
            RepositoryAction.ManagedExternally => Lang.Text("Setup.Update.StatusText.Repository.External"),
            RepositoryAction.Install when Repository.MayDowngrade => Lang.Text("Setup.Update.StatusText.Repository.Older"),
            RepositoryAction.Install => Lang.Text("Setup.Update.StatusText.Available"),
            RepositoryAction.Current => Lang.Text("Setup.Update.StatusText.Latest"),
            RepositoryAction.Restart => Lang.Text("Setup.Update.StatusText.Repository.Restart"),
            RepositoryAction.Refresh => Lang.Text("Setup.Update.StatusText.Repository.Refresh"),
            RepositoryAction.SwitchChannel => Lang.Text("Setup.Update.StatusText.Repository.Switch", ChannelName(_package?.Channel)),
            RepositoryAction.Configure when Repository.ActiveChannel is not null =>
                Lang.Text("Setup.Update.StatusText.Repository.Reconfigure"),
            RepositoryAction.Configure => Lang.Text("Setup.Update.StatusText.Repository.Configure"),
            RepositoryAction.Unavailable => Lang.Text("Setup.Update.StatusText.Repository.Unavailable", PackageManager),
            _ => Lang.Text("Setup.Update.StatusText.Repository.Unknown")
        }
    };

    private async Task<DialogResult> ShowRepositoryDialogAsync(MarkdownDialogRequest request)
    {
        if (_repositoryDialog is not null) return DialogResult.Cancel;
        using var source = new CancellationTokenSource();
        _repositoryDialog = source;
        try
        {
            return await Dialog.ShowAsync(request, source.Token);
        }
        finally
        {
            _repositoryDialog = null;
        }
    }

    public async Task ShowRepositoryInfoAsync()
    {
        if (!CheckAgainEnabled || _package is not { } package || !ShowRepositoryInfo) return;

        var address = Repository?.Action is RepositoryAction.Configure or RepositoryAction.SwitchChannel
            ? Lang.Text("Setup.Update.Repository.NewAddress")
            : Lang.Text("Setup.Update.Repository.Address");
        var keys = string.Join('\n', package.Fingerprints.Concat(package.PackageFingerprints).Distinct());
        await ShowRepositoryDialogAsync(
            new MarkdownDialogRequest
            {
                Title = RepositoryTitle,
                Content = $"{address}\n```\n{package.BaseUrl}\n```\n\n{Lang.Text("Setup.Update.Repository.Key")}\n```\n{keys}\n```",
                Buttons = DialogButtons.Close
            });
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionParagraphs))]
    public partial string Description { get; private set; } = string.Empty;

    public string[] DescriptionParagraphs =>
        Description.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChangelog))]
    [NotifyPropertyChangedFor(nameof(ShowTools))]
    [NotifyPropertyChangedFor(nameof(ChangelogText))]
    public partial string? ChangelogUrl { get; private set; }

    public bool ShowChangelog => ChangelogUrl is not null;

    public string ChangelogText => ChangelogUrl?.Contains("/commits/", StringComparison.Ordinal) == true
        ? Lang.Text("Setup.Update.ButtonText.Changelog.Commits")
        : DisplayedRelease is null
            ? Lang.Text("Setup.Update.ButtonText.Changelog.View")
            : Lang.Text("Setup.Update.ButtonText.Changelog.Details");

    internal static string? GetChangelogUrl(string version, string? commit, bool githubPublished)
    {
        const string repository = "https://github.com/PCL-Community/PCL-CE";
        var nightly = ApiV3Options.InstalledChannel(version) == UpdateChannel.Nightly;
        if (githubPublished && !nightly)
            return $"{repository}/releases/tag/v{Uri.EscapeDataString(version.TrimStart('v', 'V'))}";

        if (commit is { Length: 40 } && commit.All(char.IsAsciiHexDigit)
            && (!nightly || version.EndsWith("." + commit[..12], StringComparison.OrdinalIgnoreCase)))
            return $"{repository}/commits/{commit}";

        var hash = version.AfterLast(".");
        return nightly && hash.Length == 12 && hash.All(char.IsAsciiHexDigit)
            ? $"{repository}/commits/{hash}"
            : null;
    }

    private static async Task<ApiV3ReleaseNotesResponse?> LoadChangelogAsync(string releaseId, string locale)
    {
        try
        {
            return await UpdateManager.Client.GetReleaseNotesAsync(releaseId, locale);
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Update", "读取更新日志失败");
            return null;
        }
    }

    private async Task RefreshChangelogAsync()
    {
        var revision = ++_notesRevision;
        var locale = LocalizationService.CurrentLanguage.Code;
        _changelogLocale = locale;
        var release = DisplayedRelease;
        var version = release?.VersionName ?? Basics.VersionName;
        var commit = release is null ? Basics.Metadata.Version.Commit : release.Commit;
        var id = release is null ? Basics.Metadata.Version.ReleaseId : release.ReleaseId;
        var localized = release?.NotesLocale == locale;
        Description = release is null ? string.Empty : localized
            ? release.Description
            : UpdateReleaseInfo.GetDescription(release.FallbackChangelog, commit);
        ChangelogUrl = GetChangelogUrl(version, commit, release?.GitHubPublished == true);
        if (localized || string.IsNullOrEmpty(id) || _snapshot.Stage == UpdateStage.Checking) return;

        var key = (id, locale);
        if (!_notes.TryGetValue(key, out var task))
        {
            task = LoadChangelogAsync(id, locale);
            _notes[key] = task;
        }

        var notes = await task;
        if (notes is null && _notes.GetValueOrDefault(key) == task) _notes.Remove(key);
        if (!_attached || revision != _notesRevision || notes is null
            || notes.Version != version || notes.VersionCode != (release?.VersionCode ?? Basics.VersionCode))
            return;

        if (release is not null && !string.IsNullOrWhiteSpace(notes.NotesMarkdown))
            Description = UpdateReleaseInfo.GetDescription(notes.NotesMarkdown, commit);
        ChangelogUrl = GetChangelogUrl(version, commit, notes.GitHubPublished);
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
        _repositoryDialog?.Cancel();
        _notesRevision++;
        _copyRevision++;
        CommandCopied = false;
        UpdateManager.SnapshotChanged -= OnSnapshotChanged;
        _changelogLocale = null;
    }

    partial void OnUpdateModeIndexChanged(int value)
    {
        if (value < 0 || value + ModeOffset > 3) return;
        Config.Update.UpdateMode = (LauncherAutoUpdateBehavior)(value + ModeOffset);
    }

    public void Reload()
    {
        UpdateModeIndex = (int)UpdateManager.EffectiveUpdateMode - ModeOffset;
    }

    public void SyncFromCurrentSnapshot()
    {
        ApplySnapshot(UpdateManager.Snapshot);
    }

    public async Task CheckUpdateAsync()
    {
        if (_checking) return;
        if (UpdateManager.IsDownloading)
        {
            SyncFromCurrentSnapshot();
            return;
        }

        _checking = true;
        var channel = ApiV3Options.SelectedChannel;
        ApplySnapshot(new UpdateSnapshot(UpdateStage.Checking, UpdateManager.Target, channel));
        try
        {
            var snapshot = await UpdateManager.CheckForUpdateAsync(channel);
            ApplySnapshot(snapshot);
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Update", "检查更新失败");
            ApplySnapshot(new UpdateSnapshot(UpdateStage.Failed, UpdateManager.Target, channel));
        }
        finally
        {
            _checking = false;
            ChannelEnabled = !_snapshot.IsBusy;
            OnPropertyChanged(nameof(CheckAgainEnabled));
        }
    }

    /// <summary>点击安装：等待重启时直接重启安装，否则按平台更新模式触发下载或外部引导。</summary>
    public async Task StartUpdateAsync()
    {
        if (_snapshot.Stage == UpdateStage.Checking || !ShowInstallAction
            || !ReferenceEquals(_snapshot, UpdateManager.Snapshot)) return;
        if (UpdateManager.IsDownloading)
        {
            UpdateManager.Engine.CancelDownload();
            return;
        }

        if (UpdateManager.Snapshot.Stage == UpdateStage.ManualInstall)
        {
            var selectedRelease = _snapshot;
            var dialog = await Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = VersionText,
                    Content = Lang.Text("Setup.Update.Dialog.Mac.ManualInstall.Message"),
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Setup.Update.ButtonText.Mac.Download")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel")))
                });
            if (dialog.Button != 1
                || !ReferenceEquals(selectedRelease, UpdateManager.Snapshot)) return;
        }

        var target = UpdateManager.Target;
        if (target.IsAppTranslocated)
        {
            await Dialog.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Setup.Update.Dialog.AppTranslocated.Title"),
                    Content = Lang.Text("Setup.Update.Dialog.AppTranslocated.Message"),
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
        ApplySnapshot(snapshot);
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
                            ShowErrorsOnSubmitOnly = true,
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
                ApplySnapshot(snapshot);
        });
    }

    internal void ApplySnapshot(UpdateSnapshot snapshot)
    {
        if (!ReferenceEquals(_snapshot, snapshot))
        {
            _repositoryDialog?.Cancel();
            _copyRevision++;
            CommandCopied = false;
        }

        var progressOnly = _snapshot.Stage == snapshot.Stage && ShowProgress
            && ReferenceEquals(_snapshot.Release, snapshot.Release);
        var previousManager = PackageManager;
        var previousRelease = DisplayedRelease;
        var previousStage = _snapshot.Stage;
        _previousResult = snapshot.Stage == UpdateStage.Checking
            && snapshot.Channel == _snapshot.Channel && snapshot.Target == _snapshot.Target
            && !IsRepositoryStale(DisplayedSnapshot) && (ShowCheckAgain || ShowRecheckLink)
            ? DisplayedSnapshot : null;
        _snapshot = snapshot;
        if (previousManager != PackageManager) OnPropertyChanged(nameof(PackageManager));
        OnPropertyChanged(nameof(Progress));
        if (progressOnly)
        {
            OnPropertyChanged(nameof(StatusText));
            return;
        }

        _externalUpdateButtonKey = null;
        ChannelEnabled = !_checking && !snapshot.IsBusy;
        UpdateButtonEnabled = snapshot.Stage is not (UpdateStage.Checking or UpdateStage.Verifying);
        _package = Target.IsPackageManaged
            ? DisplayedSnapshot.Release?.RepositoryPackages?.SingleOrDefault(pkg =>
                pkg.Repository == (Target.PackageFormat == "deb" ? "apt" : "rpm"))
            : null;
        if (!ReferenceEquals(previousRelease, DisplayedRelease)
            || previousStage == UpdateStage.Checking && snapshot.Stage != UpdateStage.Checking
            || _changelogLocale != LocalizationService.CurrentLanguage.Code)
            _ = RefreshChangelogAsync();

        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ShowProgress));
        OnPropertyChanged(nameof(ShowCheckAgain));
        OnPropertyChanged(nameof(CheckAgainEnabled));
        OnPropertyChanged(nameof(ShowInstallAction));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(CheckAgainText));
        OnPropertyChanged(nameof(ShowRecheckLink));
        OnPropertyChanged(nameof(ShowTools));
        OnPropertyChanged(nameof(ChangelogText));
        OnPropertyChanged(nameof(ShowRepositoryInfo));
        OnPropertyChanged(nameof(RestartRequired));
        OnPropertyChanged(nameof(ConfirmDowngrade));
        OnPropertyChanged(nameof(CopyCommandText));
        OnPropertyChanged(nameof(ShowCommand));
        OnPropertyChanged(nameof(RepositoryCommand));
    }

    private static string ChannelName(string? slug)
    {
        return slug switch
        {
            "stable" => Lang.Text("Setup.Update.StatusText.Channel.Release"),
            "beta" => Lang.Text("Setup.Update.StatusText.Channel.Beta"),
            "nightly" => Lang.Text("Setup.Update.StatusText.Channel.Nightly"),
            _ => Lang.Text("Setup.Update.StatusText.Channel.None")
        };
    }

    public async Task CopyRepositoryCommandAsync()
    {
        if (!CheckAgainEnabled || !HasCommand(_snapshot)
            || Repository is not { Command: { } command } status || _package is null)
            return;

        var snapshot = _snapshot;
        if (status.MayDowngrade)
        {
            var result = await ShowRepositoryDialogAsync(
                new MarkdownDialogRequest
                {
                    Title = Lang.Text("Setup.Update.Dialog.Repository.Downgrade.Title"),
                    Content = Lang.Text(
                        "Setup.Update.Dialog.Repository.Downgrade.Message",
                        status.InstalledVersion,
                        _package.PackageVersion) + $"\n\n```\n{command}\n```",
                    Buttons = DialogButtons.From(
                        DialogButton.Create(Lang.Text("Setup.Update.ButtonText.Repository.CopyCommand")),
                        DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                    IsWarn = true
                });
            if (result.Button != 1) return;
        }

        if (!_attached || !HasRepositoryAction || !ReferenceEquals(snapshot, UpdateManager.Snapshot)
            || !ReferenceEquals(snapshot, _snapshot))
            return;

        try
        {
            var clipboard = ApplicationRuntime.GetRequiredService<IClipboardService>();
            if (!await clipboard.SetTextAsync(command))
            {
                CommandCopied = false;
                HintService.Show(Hints.Error(Lang.Text("Setup.Update.Hint.Repository.CopyFailed")));
                return;
            }
            if (!_attached || !ReferenceEquals(snapshot, _snapshot)) return;
            var revision = ++_copyRevision;
            CommandCopied = true;
            await Task.Delay(1600);
            if (_copyRevision == revision) CommandCopied = false;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Update.Hint.Repository.CopyFailed"),
                LauncherLogLevel.Hint);
        }
    }

    public void SetExternalUpdateButtonText(string textKey, params object?[] args)
    {
        _externalUpdateButtonKey = textKey;
        _externalUpdateButtonArgs = args;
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
}
