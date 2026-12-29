using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Navigation;

namespace PCL.Test.Navigation;

[TestClass]
public sealed class FeedbackDetailTest
{
    [TestMethod]
    public void DetailUsesTheSameStatusAsTheSelectedGroup()
    {
        var item = Item("https://github.com/PCL-Community/PCL-CE/issues/128");
        item.LabelIds.AddRange(
        [
            "unknown", ((long)PageSetupFeedbackViewModel.TagId.Pause).ToString(),
            ((long)PageSetupFeedbackViewModel.TagId.Completed).ToString()
        ]);
        var model = new PageSetupFeedbackViewModel();

        model.SetItems([item]);

        Assert.HasCount(1, model.PauseRows);
        Assert.IsEmpty(model.CompletedRows);
        var row = model.PauseRows[0];
        Assert.AreSame(item, row.Feedback);
        Assert.AreEqual("Setup.Feedback.Status.Paused", row.StatusKey);
    }

    [TestMethod]
    [DataRow("https://github.com/PCL-Community/PCL-CE/issues/128", true)]
    [DataRow("https://github.com.example.org/issues/128", false)]
    [DataRow("file:///tmp/issue", false)]
    [DataRow("http://github.com/issues/128", false)]
    [DataRow("", false)]
    public void OnlyGitHubPermalinksEnableTheExternalAction(string url, bool enabled)
    {
        var detail = new FeedbackDetailParameter(Item(url), null);

        Assert.AreEqual(enabled ? url : null, detail.GitHubUrl?.AbsoluteUri);
    }

    private static FeedbackItem Item(string url)
    {
        return new FeedbackItem
        {
            Id = "128",
            Title = "Issue",
            Content = "Details",
            User = "author",
            CreatedAt = DateTime.UnixEpoch,
            Type = "Bug",
            LabelIds = [],
            Url = url
        };
    }
}