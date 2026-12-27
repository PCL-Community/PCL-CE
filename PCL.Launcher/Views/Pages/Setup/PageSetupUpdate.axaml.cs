using Avalonia.Threading;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.Updates;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Setup;

/// <summary>
/// 更新设置页：更新通道、自动更新行为与 APIv3 检查更新入口。检查更新、安装进度与更新日志由
/// <see cref="PageSetupUpdateViewModel" /> 负责。
/// </summary>
public partial class PageSetupUpdate : MyPageRight
{
    private bool _loaded;
    private bool _reloading;

    public PageSetupUpdate()
    {
        InitializeComponent();
        PanScroll = PanBack;
        DataContext = ViewModel;
        InitializeUpdateSources();
        BtnRepositoryCheck.Click += async (_, _) => await ViewModel.CheckUpdateAsync();
        BtnRepositoryAction.Click += (_, _) =>
            ViewModel.ShowRepositorySteps = !ViewModel.ShowRepositorySteps;
        BtnRepositoryCopy.Click += async (_, _) => await ViewModel.CopyRepositoryCommandAsync();

        ComboSystemUpdateChannel.SelectionChanged += async (_, _) =>
            await OnChannelChangedAsync();
        BtnCheckAgain.Click += async (_, _) => await ViewModel.CheckUpdateAsync();
        BtnChangelog.Click += async (_, _) => await ViewModel.ShowCurrentChangelogAsync();
        BtnChangelogDetail.Click += async (_, _) => await ViewModel.ShowChangelogAsync();
        BtnUpdate.Click += async (_, _) => await ViewModel.StartUpdateAsync();
        ComboSystemUpdateMode.IsEnabled = UpdateManager.SupportsInAppUpdate;
        Loaded += async (_, _) =>
        {
            ViewModel.Attach();
            if (_loaded) return;
            _loaded = true;
            Reload();
            await ViewModel.CheckUpdateAsync();
        };
        Unloaded += (_, _) => ViewModel.Detach();
    }

    public PageSetupUpdateViewModel ViewModel { get; } = new();

    private MyComboBoxItem SelectedChannelItem =>
        ApiV3Options.SelectedChannel switch
        {
            UpdateChannel.Nightly => NightlyChannel,
            UpdateChannel.Beta => BetaChannel,
            _ => ReleaseChannel
        };

    public void SetUpdateButton(string textKey, bool enabled, params object?[] args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetUpdateButton(textKey, enabled, args));
            return;
        }

        ViewModel.SetExternalUpdateButtonText(textKey, args);
        ViewModel.UpdateButtonEnabled = enabled;
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        PanBack.ScrollToHome();
        ViewModel.Attach();
        if (!_loaded) return;
        Reload();
        ViewModel.SyncFromCurrentSnapshot();
    }

    public override void OnNavigatedFrom()
    {
    }

    private void Reload()
    {
        _reloading = true;
        try
        {
            ViewModel.Reload();
            ComboSystemUpdateChannel.SelectedItem = SelectedChannelItem;
        }
        finally
        {
            _reloading = false;
        }
    }

    private async Task OnChannelChangedAsync()
    {
        if (_reloading || ComboSystemUpdateChannel.SelectedIndex < 0) return;
        var selected = ComboSystemUpdateChannel.SelectedItem;
        var channel = selected == NightlyChannel ? UpdateChannel.Nightly
            : selected == BetaChannel ? UpdateChannel.Beta : UpdateChannel.Release;
        if (!await ViewModel.ChangeChannelAsync(channel))
        {
            _reloading = true;
            try
            {
                ComboSystemUpdateChannel.SelectedItem = SelectedChannelItem;
            }
            finally
            {
                _reloading = false;
            }

            return;
        }

        RefreshUpdateSources();
        if (!CardAnnouncements.IsSwapped) Announcements.Reload();
        await ViewModel.CheckUpdateAsync();
    }
}