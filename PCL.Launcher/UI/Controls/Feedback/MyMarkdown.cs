// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Controls;
using Avalonia.Metadata;
using Avalonia.VisualTree;

namespace PCL.UI.Controls;

public sealed class MyMarkdown : Decorator
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<MyMarkdown, string>(nameof(Text), string.Empty);

    public static readonly StyledProperty<string?> RepositoryProperty =
        AvaloniaProperty.Register<MyMarkdown, string?>(nameof(Repository));

    public static readonly StyledProperty<bool> IsGitHubIssueProperty =
        AvaloniaProperty.Register<MyMarkdown, bool>(nameof(IsGitHubIssue));

    public MyMarkdown()
    {
        MarkdownContent.ConfigureHost(this);
    }

    [Content]
    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Repository
    {
        get => GetValue(RepositoryProperty);
        set => SetValue(RepositoryProperty, value);
    }

    public bool IsGitHubIssue
    {
        get => GetValue(IsGitHubIssueProperty);
        set => SetValue(IsGitHubIssueProperty, value);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!e.HeightChanged) return;
        foreach (var card in this.GetVisualAncestors().OfType<MyCard>())
            card.SkipCurrentResizeAnimation();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty
            || change.Property == RepositoryProperty
            || change.Property == IsGitHubIssueProperty)
            Child = string.IsNullOrWhiteSpace(Text)
                ? null
                : MarkdownContent.Create(Text, Repository, IsGitHubIssue);
    }
}