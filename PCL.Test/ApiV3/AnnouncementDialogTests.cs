using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.UI;
using PCL.Core.UI.Dialogs;
using PCL.UI;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class AnnouncementDialogTests
{
    private static ApiV3AnnouncementItem Announcement =>
        new()
        {
            Id = "notice",
            Title = "News",
            BodyMarkdown = "Update available",
            Pinned = true,
            Actions =
            [
                new ApiV3AnnouncementAction
                {
                    Label = "Download",
                    Url = "https://example.org/download"
                },
                new ApiV3AnnouncementAction
                {
                    Label = "Notes",
                    Url = "https://example.org/notes"
                },
                new ApiV3AnnouncementAction
                {
                    Label = "[Support]",
                    Url = "https://support.example.org/help"
                }
            ]
        };

    [TestMethod]
    public async Task LastActionIsAvailableWithoutEmbeddingItsLabelInMarkdown()
    {
        var dialogs = new Dialogs(new DialogResult(1), new DialogResult(1, SelectedIndex: 2));
        var opened = new List<string>();
        var shown =
            await UpdateUiBridge.ShowAnnouncementDialogAsync(Announcement, dialogs, opened.Add);

        Assert.IsTrue(shown);
        var notice = (MarkdownDialogRequest)dialogs.Requests[0];
        Assert.AreEqual("Update available", notice.Content);
        Assert.IsFalse(notice.IsWarn);
        var menu = (SelectDialogRequest)dialogs.Requests[1];
        Assert.HasCount(3, menu.Options);
        Assert.AreEqual("[Support]", menu.Options[2].Text);
        Assert.AreEqual("support.example.org", menu.Options[2].Description);
        Assert.HasCount(1, opened);
        Assert.AreEqual("https://support.example.org/help", opened[0]);
    }

    [TestMethod]
    public async Task EscapeAtEitherStepNeverOpensAWebsite()
    {
        var opened = new List<string>();
        var dialogs = new Dialogs(DialogResult.Cancel);
        Assert.IsTrue(
            await UpdateUiBridge.ShowAnnouncementDialogAsync(Announcement, dialogs, opened.Add));
        Assert.HasCount(1, dialogs.Requests);
        var buttons = dialogs.Requests[0].Buttons;
        Assert.AreEqual(DialogResult.Cancel.Button, buttons.Length);
        Assert.IsNull(buttons[^1].OnClick);

        var menu = new Dialogs(new DialogResult(1), DialogResult.Cancel);
        Assert.IsTrue(
            await UpdateUiBridge.ShowAnnouncementDialogAsync(Announcement, menu, opened.Add));
        Assert.IsEmpty(opened);
    }

    [TestMethod]
    public async Task MissingPresenterDoesNotMarkAnnouncementRead()
    {
        var dialogs = new Dialogs(DialogResult.None);
        var shown = await UpdateUiBridge.ShowAnnouncementDialogAsync(
            Announcement with
            {
                Actions = []
            },
            dialogs,
            _ => Assert.Fail());

        Assert.IsFalse(shown);
        Assert.HasCount(1, dialogs.Requests);
        Assert.AreEqual(1, dialogs.Requests[0].Buttons.Length);
    }

    private sealed class Dialogs(params DialogResult[] results) : IDialogService
    {
        public List<DialogRequest> Requests { get; } = [];

        public Task<DialogResult> ShowAsync(
            DialogRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(results[Requests.Count - 1]);
        }

        public void ShowNotification(DialogRequest request)
        {
            Assert.Fail();
        }
    }
}