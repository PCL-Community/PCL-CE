using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.Updates;
using PCL.Core.ViewModel;
using PCL.Text;

namespace PCL;

/// <summary>设置页面中「更新」页的视图模型。</summary>
public partial class PageSetupUpdateViewModel : ViewModelBase
{
    private readonly UpdateBackend _backend;
    private readonly UpdatePolicy _policy;

    private bool _checking;
    private object?[] _descArgs = [];
    private string _descKey = "Setup.Update.Checking";
    private object?[] _externalUpdateButtonArgs = [];
    private string? _externalUpdateButtonKey;
    private bool _hasStatusText;
    private UpdateSnapshot _snapshot = new(UpdateStage.Idle);
    private UpdateButtonState _updateButtonState = UpdateButtonState.Install;
    private double _updateProgress;

    public PageSetupUpdateViewModel(UpdateBackend backend, UpdatePolicy policy)
    {
        _backend = backend;
        _policy = policy;
        _backend.SnapshotChanged += OnSnapshotChanged;
    }

    [ObservableProperty] public partial bool ChangelogDetailEnabled { get; set; } = true;

    [ObservableProperty] public partial bool ChannelEnabled { get; set; } = true;

    [ObservableProperty] public partial bool CheckAgainEnabled { get; set; } = true;

    [ObservableProperty] public partial string CurrentVersionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MirrorChyanKey { get; set; } = Config.Update.MirrorChyanKey;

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
            : string.IsNullOrWhiteSpace(_snapshot.Changelog)
                ? Lang.Text("Setup.Update.Changelog.Empty")
                : _snapshot.Changelog;

    public string CurrentDescText => _hasStatusText ? Lang.Text(_descKey, _descArgs) : string.Empty;

    public string? LatestChangelog => _snapshot.Changelog;

    public string UpdateButtonText =>
        _externalUpdateButtonKey is { } externalKey
            ? Lang.Text(externalKey, _externalUpdateButtonArgs)
            : _updateButtonState switch
            {
                UpdateButtonState.Progress => Lang.Number(_updateProgress, "P2"),
                UpdateButtonState.RestartInstall => Lang.Text("Setup.Update.RestartInstall"),
                UpdateButtonState.PackageManager => Lang.Text(_policy.InstallButtonKey),
                UpdateButtonState.OpenDownload => Lang.Text("Setup.Update.OpenDownload"),
                _ => Lang.Text("Setup.Update.Install")
            };

    private UpdateButtonState InstallButtonState =>
        _policy.Capability switch
        {
            UpdateCapability.PackageManager => UpdateButtonState.PackageManager,
            UpdateCapability.Manual => UpdateButtonState.OpenDownload,
            _ => UpdateButtonState.Install
        };

    partial void OnMirrorChyanKeyChanged(string value)
    {
        Config.Update.MirrorChyanKey = value ?? string.Empty;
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
        CurrentVersionText = "PCL CE " + VersionNameFormat(Basics.VersionName);
        MirrorChyanKey = Config.Update.MirrorChyanKey;
        UpdateModeIndex = Math.Clamp((int)Config.Update.UpdateMode, 0, 3);
        ApplySnapshot(_backend.Snapshot);
    }

    public async Task CheckUpdateAsync()
    {
        if (_checking) return;
        _checking = true;
        ShowUpdateCard = false;
        ShowCheckCard = true;
        SetStatusText("Setup.Update.Checking");
        CheckAgainEnabled = false;
        try
        {
            ApplySnapshot(await _backend.CheckAsync());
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
            CheckAgainEnabled = true;
        }
    }

    public async Task StartUpdateAsync()
    {
        switch (_policy.Capability)
        {
            case UpdateCapability.Manual:
                OpenReleasesPage();
                return;

            case UpdateCapability.PackageManager:
                await ShowPackageManagerAsync();
                return;
        }

        if (_snapshot.IsReadyToInstall)
        {
            await UpdateManager.UpdateRestartAsync(true);
            return;
        }

        UpdateButtonEnabled = false;
        try
        {
            await _backend.StartUpdateAsync();
            ApplySnapshot(_backend.Snapshot);

            if (_snapshot.IsReadyToInstall) await UpdateManager.UpdateRestartAsync(true);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "安装更新失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Update.Error.NetworkFailed"));
            HintService.Show(Hints.Error(Lang.Text("Setup.Update.CheckFailed")));
        }
        finally
        {
            UpdateButtonEnabled = true;
            ApplySnapshot(_backend.Snapshot);
        }
    }

    public Task SyncUpdateButtonStateAsync()
    {
        ApplySnapshot(_backend.Snapshot);
        return Task.CompletedTask;
    }

    public async Task ShowChangelogAsync()
    {
        ChangelogDetailEnabled = false;
        try
        {
            var content = _snapshot.Changelog;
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

    public static void OpenReleasesPage()
    {
        Basics.OpenPath("https://github.com/PCL-Community/PCL2-CE/releases");
    }

    /// <summary>切换更新通道；返回 false 表示用户取消，调用方需要把下拉恢复原值。</summary>
    public async Task<bool> ChangeChannelAsync(int index)
    {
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
            await _backend.SetChannelAsync((ReleaseChannel)index);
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

    public void SetExternalUpdateButtonText(string textKey, params object?[] args)
    {
        _externalUpdateButtonKey = textKey;
        _externalUpdateButtonArgs = args;
        OnPropertyChanged(nameof(UpdateButtonText));
    }

    private void OnSnapshotChanged(object? sender, UpdateSnapshot snapshot)
    {
        if (Dispatcher.UIThread.CheckAccess())
            ApplySnapshot(snapshot);
        else
            Dispatcher.UIThread.Post(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(UpdateSnapshot snapshot)
    {
        _snapshot = snapshot;

        ShowCheckCard = !snapshot.HasUpdate;
        ShowUpdateCard = snapshot.HasUpdate;
        UpdateNameText = snapshot.Version is null
            ? string.Empty
            : "PCL CE " + VersionNameFormat(snapshot.Version.Name);

        switch (snapshot.Stage)
        {
            case UpdateStage.Checking:
                SetStatusText("Setup.Update.Checking");
                UpdateButtonEnabled = false;
                break;
            case UpdateStage.UpToDate:
                SetStatusText("Setup.Update.Latest");
                SetUpdateButtonState(InstallButtonState);
                UpdateButtonEnabled = true;
                break;
            case UpdateStage.UpdateAvailable:
                SetUpdateButtonState(InstallButtonState);
                UpdateButtonEnabled = true;
                break;
            case UpdateStage.Downloading:
            case UpdateStage.Verifying:
                SetUpdateProgress(snapshot.Progress);
                UpdateButtonEnabled = false;
                break;
            case UpdateStage.ReadyToInstall:
                SetUpdateButtonState(UpdateButtonState.RestartInstall);
                UpdateButtonEnabled = true;
                break;
            case UpdateStage.Installing:
                SetUpdateButtonState(UpdateButtonState.Progress);
                _updateProgress = 1d;
                UpdateButtonEnabled = false;
                break;
            case UpdateStage.Failed:
                SetStatusText("Setup.Update.CheckFailed");
                SetUpdateButtonState(InstallButtonState);
                UpdateButtonEnabled = true;
                break;
            case UpdateStage.Unsupported:
                SetStatusText(
                    _policy.Capability == UpdateCapability.PackageManager
                        ? "Setup.Update.PackageManager"
                        : "Update.ManualDownloadRequired");
                SetUpdateButtonState(InstallButtonState);
                UpdateButtonEnabled = true;
                break;
            default:
                SetUpdateButtonState(InstallButtonState);
                UpdateButtonEnabled = true;
                break;
        }

        OnPropertyChanged(nameof(ChangelogText));
        OnPropertyChanged(nameof(LatestChangelog));
    }

    private async Task ShowPackageManagerAsync()
    {
        // TODO: 确认 deb/rpm 包名、仓库配置和升级命令后再展示具体命令。
        await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Update.Title"),
                Content = Lang.Text("Setup.Update.PackageManager"),
                Buttons = DialogButtons.Ok
            });
    }

    private void SetStatusText(string key, params object?[] args)
    {
        _descKey = key;
        _descArgs = args;
        _hasStatusText = true;
        OnPropertyChanged(nameof(CurrentDescText));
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
        _updateProgress = progress;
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

    private enum UpdateButtonState
    {
        Install,
        OpenDownload,
        PackageManager,
        RestartInstall,
        Progress
    }
}