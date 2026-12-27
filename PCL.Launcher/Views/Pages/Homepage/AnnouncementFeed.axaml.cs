// SPDX-License-Identifier: Apache-2.0

using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App.Localization;
using PCL.Core.UI.Controls;

namespace PCL.Views.Pages.Homepage;

public partial class AnnouncementFeed : UserControl
{
    private readonly AnnouncementFeedViewModel _feed = new();

    public AnnouncementFeed()
    {
        InitializeComponent();
        DataContext = _feed;
        MoreButton.Click += async (_, _) => await _feed.LoadAsync(false);
        RefreshButton.Click += async (_, _) => await _feed.LoadAsync(true);
        Loaded += (_, _) =>
        {
            LocalizationService.LanguageChanged += Reload;
            Reload();
        };
        Unloaded += (_, _) =>
        {
            LocalizationService.LanguageChanged -= Reload;
            _feed.Stop();
        };
    }

    public Func<bool>? ShouldLoad { get; set; }

    public void Reload()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Reload);
            return;
        }

        if (IsLoaded && ShouldLoad?.Invoke() != false) _ = _feed.LoadAsync(true);
    }
}