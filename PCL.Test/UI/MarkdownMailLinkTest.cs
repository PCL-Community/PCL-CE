using System.Linq;
using Avalonia.LogicalTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls.Markdown;

namespace PCL.Test.UI;

[TestClass]
public sealed class MarkdownMailLinkTest
{
    [TestMethod]
    [DataRow(@"复现渠道\_GitHub #42 和 @foo 或 name@example.com")]
    [DataRow(@"\#17 \@skip #42 和 @foo 或 name@example.com")]
    public void EscapesOnlyAffectTheEscapedReference(string source)
    {
        var view = new MarkdownView(source, true, "owner/repo");
        var block = view.GetLogicalDescendants().OfType<MarkdownText>().Single();
        var text = block.Inlines!.Text!;
        Assert.AreSequenceEqual(
            ["#42", "@foo", "name@example.com"],
            block
                .LinkRanges(0, text.Length)
                .Select(range => text.Substring(range.Start, range.Length))
                .ToArray());
    }

    [TestMethod]
    public void MailLinksPreserveLabelsAndExcludeCodeAndPunctuation()
    {
        var view = new MarkdownView(
            """
            联系：name+test@example.com，<help@example.org> 和 [发送邮件](mailto\:test@example.com)。
            @user `sample@example.com` 与 [网页](https://example.org)
            """);
        var block = view.GetLogicalDescendants().OfType<MarkdownText>().Single();
        var text = block.Inlines!.Text!;
        var links = block
            .LinkRanges(0, text.Length)
            .Select(range => text.Substring(range.Start, range.Length))
            .ToArray();

        Assert.AreSequenceEqual(
            [
                "name+test@example.com",
                "help@example.org",
                "发送邮件",
                "@user",
                "网页"
            ],
            links);
    }

    [TestMethod]
    public void MailtoWithSubjectIsNavigableButNotAnImageSource()
    {
        const string address = "mailto:test@example.com?subject=Hello%20there";
        Assert.AreEqual(address, MarkdownInlineRenderer.ExternalAddress(address)?.AbsoluteUri);
        Assert.IsNull(MarkdownParser.WebAddress(address));
    }

    [TestMethod]
    [DataRow("mailto:example.org")]
    [DataRow("mailto://test@example.org")]
    [DataRow("mailto:test@example.org?attachment=notes")]
    public void InvalidRecipientsAndUnsupportedHeadersAreNotInteractive(string address)
    {
        var view = new MarkdownView($"[联系]({address})");
        Assert.IsFalse(view.GetLogicalDescendants().OfType<MarkdownText>().Single().IsTabStop);
    }
}