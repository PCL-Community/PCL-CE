// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Setup;

public partial class PageFeedbackDetail : MyPageRight
{
    private readonly ConditionalWeakTable<FeedbackDetailParameter, ReadingState> _states = new();
    private ReadingState? _reading;
    private Uri? _url;

    public PageFeedbackDetail()
    {
        InitializeComponent();
        PanScroll = PanBack;
        MarkdownContent.ConfigureHost(this);
        HeaderLayout.SizeChanged += (_, args) => ArrangeHeader(args.NewSize.Width);
        OpenGitHub.SizeChanged += (_, _) => ArrangeHeader(HeaderLayout.Bounds.Width);
        OpenGitHub.Click += (_, _) =>
        {
            if (_url is not null) Basics.OpenPath(_url.AbsoluteUri);
        };
        Unloaded += (_, _) =>
        {
            Description.Child = null;
            _reading = null;
        };
    }

    private void ArrangeHeader(double width)
    {
        var compact = width < 350 + OpenGitHub.DesiredSize.Width;
        Grid.SetColumn(OpenGitHub, compact ? 0 : 1);
        Grid.SetRow(OpenGitHub, compact ? 1 : 0);
        HeaderLayout.ColumnSpacing = compact ? 0 : 20;
        HeaderLayout.RowSpacing = compact && OpenGitHub.IsVisible ? 12 : 0;
        Metadata.ItemSpacing = TimeAndType.ItemSpacing = compact ? 10 : 18;
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        if (parameter is not FeedbackDetailParameter detail)
        {
            PanBack.ScrollToHome();
            _reading = null;
            _url = null;
            IssueHeader.IsVisible = false;
            Description.Child = Message("Setup.Feedback.LoadFailed");
            return;
        }

        IssueHeader.IsVisible = true;
        var item = detail.Item;
        _url = detail.GitHubUrl;
        OpenGitHub.IsVisible = _url is not null;
        IssueTitle.Text = item.Title;
        IssueStatus.IsVisible = detail.StatusKey is not null;
        if (detail.StatusKey is { } key) IssueStatus.SetLocalizedValue(TextBlock.TextProperty, key);
        AuthorGroup.IsVisible = !string.IsNullOrWhiteSpace(item.User);
        Author.Text = item.User;
        CreatedGroup.IsVisible = item.CreatedAt != default;
        var createdAt = item.CreatedAt;
        LocalizedText.Bind(
            Created,
            TextBlock.TextProperty,
            () => Lang.TimeSpan(createdAt - DateTime.Now));
        LocalizedText.Bind(CreatedGroup, ToolTip.TipProperty, () => Lang.Date(createdAt));
        TypeGroup.IsVisible = !string.IsNullOrWhiteSpace(item.Type);
        IssueType.Text = item.Type;
        TypeIcon.Icon = item.Type.Equals("Bug", StringComparison.OrdinalIgnoreCase)
            ? "lucide/bug"
            : "lucide/tag";
        TimeAndType.IsVisible = CreatedGroup.IsVisible || TypeGroup.IsVisible;
        Metadata.IsVisible =
            IssueStatus.IsVisible || AuthorGroup.IsVisible || TimeAndType.IsVisible;
        if (!_states.TryGetValue(detail, out var state))
        {
            PanBack.ScrollToHome();
            state = new ReadingState(
                string.IsNullOrWhiteSpace(item.Content)
                    ? Message("Setup.Feedback.Detail.Empty")
                    : MarkdownContent.Create(
                        item.Content,
                        PageSetupFeedbackViewModel.Repository,
                        true));
            _states.Add(detail, state);
        }
        else
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (ReferenceEquals(_reading, state) && IsEffectivelyVisible)
                        PanBack.Offset = state.Offset;
                },
                DispatcherPriority.Input);
        }

        _reading = state;
        Description.Child = state.Content;
    }

    public override void OnNavigatedFrom()
    {
        if (_reading is not null) _reading.Offset = PanBack.Offset;
    }

    private sealed class ReadingState(Control content)
    {
        public Control Content { get; } = content;
        public Vector Offset { get; set; }
    }

    private static TextBlock Message(string key)
    {
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap
        };
        text.SetLocalizedValue(TextBlock.TextProperty, key);
        return text;
    }
}
