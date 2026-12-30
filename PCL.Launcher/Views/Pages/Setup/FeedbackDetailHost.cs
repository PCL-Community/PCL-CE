// SPDX-License-Identifier: Apache-2.0

using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Navigation;

namespace PCL.Views.Pages.Setup;

public sealed class FeedbackDetailHost(PageFeedbackDetail right) : IPageHost
{
    public PageId Page => PageIds.FeedbackDetail;

    public MainTab? Tab => null;

    public double LeftWidth => 0;

    public string GetTitle(PageRoute route)
    {
        return route.Parameter is FeedbackDetailParameter { Item: var item }
            ? Lang.Text("Setup.Feedback.Detail.Title", item.Id, item.Title)
            : Lang.Text("Setup.Left.Item.Feedback");
    }

    public Control? GetLeft(PageRoute route)
    {
        return null;
    }

    public Control GetRight(PageRoute route)
    {
        return right;
    }
}