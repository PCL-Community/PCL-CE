// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Controls;
using PCL.UI;
using PCL.UI.Controls;
using PCL.UI.Dialogs;

namespace PCL.Views.Pages.Homepage;

public partial class AnnouncementFeed : UserControl
{
    private readonly AnnouncementFeedViewModel _feed = new();
    private readonly Dictionary<(UpdateChannel, string, string), bool> _collapsed = [];

    public AnnouncementFeed() : this(homepage: false)
    {
    }

    internal AnnouncementFeed(bool homepage)
    {
        InitializeComponent();
        DataContext = _feed;
        HeaderRefreshButton.IsVisible = homepage;
        RefreshButton.IsVisible = !homepage;
        if (homepage)
        {
            FeedLayout.Margin = Entries.Margin = default;
            Entries.ClipToBounds = false;
            Entries.ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = 15 });
            Entries.ItemTemplate = new FuncDataTemplate<AnnouncementRow>((row, _) =>
                row is null ? null : CreateCard(row, _feed.Rows[0] == row));
            _feed.Rows.CollectionChanged += (_, _) => UpdateHomeLayout();
            UpdateHomeLayout();
        }
        else
        {
            _feed.Rows.CollectionChanged += (_, _) => FooterDivider.IsVisible = _feed.Rows.Count > 0;
        }

        MoreButton.Click += async (_, _) => await _feed.LoadAsync(false);
        RetryButton.Click += async (_, _) => await _feed.LoadAsync(false);
        HeaderRefreshButton.Click += (_, _) => Reload();
        RefreshButton.Click += (_, _) => Reload();
        Loaded += (_, _) =>
        {
            AnnouncementManager.ReadChanged += OnReadChanged;
            if (_feed.Rows.Count > 0)
                _feed.MarkRead(AnnouncementManager.GetShowedAnnouncementIds());
            LocalizationService.LanguageChanged += Reload;
            Reload();
        };
        Unloaded += (_, _) =>
        {
            AnnouncementManager.ReadChanged -= OnReadChanged;
            LocalizationService.LanguageChanged -= Reload;
            _feed.Stop();
        };
    }

    public Func<bool>? ShouldLoad { get; set; }

    private void UpdateHomeLayout()
    {
        var empty = _feed.Rows.Count == 0;
        EmptyCard.IsVisible = empty;
        Footer.IsVisible = !empty;
        HeaderRefreshButton.Margin = empty ? new Thickness(9) : new Thickness(0, 9, 36, 0);
    }

    private MyCard CreateCard(AnnouncementRow row, bool first)
    {
        var key = (ApiV3Options.SelectedChannel, LocalizationService.CurrentLanguage.Code, row.Id);
        var card = new MyCard
        {
            DataContext = row,
            Title = row.Title,
            CanSwap = true,
            IsSwapped = _collapsed.GetValueOrDefault(key, !first),
            SwapContentTemplate = new FuncDataTemplate<AnnouncementRow>((_, _) => CreateBody(row))
        };
        var title = card.MainTextBlock;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.IsHitTestVisible = true;
        ToolTip.SetTip(title, $"{row.Title}\n{row.Info}");
        AutomationProperties.SetName(card, row.Title);

        var right = first ? 66 : 36;
        var tags = new ContentPresenter
        {
            Content = row,
            ContentTemplate = (IDataTemplate)Resources["AnnouncementTags"]!,
            VerticalAlignment = VerticalAlignment.Center
        };
        card.Children.Add(new Border
        {
            Child = tags,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Height = MyCard.SwapedHeight,
            Margin = new Thickness(0, 0, right, 0),
            IsHitTestVisible = false
        });
        title.Margin = new Thickness(15, 0, right, 0);
        tags.SizeChanged += (_, e) => title.Margin = new Thickness(15, 0, right + e.NewSize.Width + 6, 0);
        void RememberSelection()
        {
            _collapsed[key] = card.IsSwapped;
            row.MarkRead();
        }

        card.Swap += (_, _) => RememberSelection();
        KeyboardActivation.Attach(card, () =>
        {
            card.IsSwapped = !card.IsSwapped;
            RememberSelection();
        }, () => card.IsFocused);
        return card;
    }

    private static Control CreateBody(AnnouncementRow row)
    {
        var body = new StackPanel { Margin = new Thickness(25, 40, 23, 15) };
        body.Children.Add(MyMsgMarkdownRenderer.Render(row.Item.BodyMarkdown));
        var actions = new WrapPanel();
        foreach (var action in row.Item.Actions)
        {
            if (string.IsNullOrWhiteSpace(action.Label) || !AnnouncementManager.IsSafeActionUrl(action.Url))
                continue;
            var url = new Uri(action.Url.Trim(), UriKind.Absolute);
            var button = new MyButton
            {
                Text = action.Label.Trim(),
                MinHeight = 30,
                MaxWidth = 280,
                Padding = new Thickness(13, 5),
                Margin = new Thickness(0, 10, 10, 0),
                ColorType = actions.Children.Count == 0
                    ? MyButton.ColorState.Highlight
                    : MyButton.ColorState.Normal
            };
            ToolTip.SetTip(button, url.AbsoluteUri);
            button.Click += (_, _) =>
            {
                row.MarkRead();
                UiInteraction.OpenWebsite(url.AbsoluteUri);
            };
            actions.Children.Add(button);
        }

        if (actions.Children.Count > 0) body.Children.Add(actions);
        return body;
    }

    private void OnReadChanged(IReadOnlySet<string> read)
    {
        Dispatcher.UIThread.Post(() => _feed.MarkRead(read));
    }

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
