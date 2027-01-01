using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.Updates;
using PCL.Navigation;
using PCL.UI;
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
        if (!UpdateManager.SupportsInAppUpdate)
        {
            ComboSystemUpdateMode.Items.RemoveAt(0);
            ComboSystemUpdateMode.Items.RemoveAt(0);
        }

        var repositoryExpiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        repositoryExpiry.Tick += (_, _) => ViewModel.CheckRepositoryExpiry();
        DataContext = ViewModel;
        RefreshRepositoryTag();
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ViewModel.PackageManager) or null or "")
                RefreshRepositoryTag();
            if (args.PropertyName is nameof(ViewModel.ShowRepositoryInfo))
                repositoryExpiry.IsEnabled = IsLoaded && ViewModel.ShowRepositoryInfo;
            if (args.PropertyName is nameof(ViewModel.CommandCopied))
            {
                BtnRepositoryCopy.SvgIcon = ViewModel.CommandCopied ? "lucide/check" : "lucide/copy";
                BtnDowngrade.MinWidth = ViewModel.CommandCopied ? BtnDowngrade.Bounds.Width : 0;
            }
        };
        VersionHeader.SizeChanged += (_, _) => ArrangeVersionActions();
        VersionActions.SizeChanged += (_, _) => ArrangeVersionActions();
        RepositoryTag.SizeChanged += (_, _) => ArrangeVersionActions();
        VersionName.SizeChanged += (_, _) => ArrangeVersionActions();
        InitializeUpdateSources();
        BtnRepositoryInfo.Click += async (_, _) => await ViewModel.ShowRepositoryInfoAsync();
        BtnRestart.Click += (_, _) =>
        {
            if (ViewModel.RestartRequired && UpdateManager.Snapshot.RepositoryStatus?.Action
                == PCL.Core.Platform.RepositoryAction.Restart)
                UiInteraction.Restart();
        };
        BtnDowngrade.Click += async (_, _) => await ViewModel.CopyRepositoryCommandAsync();
        BtnRepositoryCopy.Click += async (_, _) => await ViewModel.CopyRepositoryCommandAsync();

        ComboSystemUpdateChannel.SelectionChanged += async (_, _) =>
            await OnChannelChangedAsync();
        BtnCheckAgain.Click += async (_, _) => await ViewModel.CheckUpdateAsync();
        BtnRecheck.Click += async (_, _) => await ViewModel.CheckUpdateAsync();
        BtnChangelog.Click += (_, _) =>
        {
            if (ViewModel.ChangelogUrl is { } url) UiInteraction.OpenWebsite(url);
        };
        BtnUpdate.Click += async (_, _) => await ViewModel.StartUpdateAsync();
        Loaded += async (_, _) =>
        {
            ViewModel.Attach();
            if (_loaded)
            {
                ViewModel.SyncFromCurrentSnapshot();
                return;
            }
            _loaded = true;
            Reload();
            await ViewModel.CheckUpdateAsync();
        };
        Unloaded += (_, _) =>
        {
            repositoryExpiry.Stop();
            ViewModel.Detach();
        };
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

    private void RefreshRepositoryTag()
    {
        TagPanelHelper.FillPlain(
            RepositoryTag,
            ViewModel.PackageManager is null ? [] : [ViewModel.RepositoryTitle]);
        if (RepositoryTag.Children is [Border { Child: TextBlock label }])
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("ColorBrushGray2"));
    }

    private void ArrangeVersionActions()
    {
        var titleWidth = VersionName.DesiredSize.Width + RepositoryTag.DesiredSize.Width;
        var narrow = VersionActions.Bounds.Width > 0 && VersionHeader.Bounds.Width - VersionActions.Bounds.Width
            < 74 + Math.Max(265, titleWidth);
        Grid.SetColumnSpan(VersionDetails, narrow ? 2 : 1);
        Grid.SetRow(VersionActions, narrow ? 1 : 0);
        Grid.SetColumn(VersionActions, narrow ? 1 : 2);
        Grid.SetColumnSpan(VersionActions, narrow ? 2 : 1);
        VersionActions.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        VersionActions.Margin = narrow ? new Thickness(0, 10, 0, 0) : default;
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
