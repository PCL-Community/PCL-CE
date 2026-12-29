// SPDX-License-Identifier: Apache-2.0

using Avalonia.Controls;
using Avalonia.Media;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Setup;

public partial class PageFeedbackDetail : MyPageRight
{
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
        Unloaded += (_, _) => Description.Child = null;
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
        PanBack.ScrollToHome();
        if (parameter is not FeedbackDetailParameter detail)
        {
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
        Description.Child = string.IsNullOrWhiteSpace(item.Content)
            ? Message("Setup.Feedback.Detail.Empty")
            : MarkdownContent.Create(item.Content, PageSetupFeedbackViewModel.Repository, true);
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