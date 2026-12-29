using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Controls.Markdown;
using PCL.UI.Controls;
using PCL.UI.Xaml;
using PCL.Xaml;

namespace PCL.Test.UI;

[TestClass]
[DoNotParallelize]
public sealed class MyMarkdownTest
{
    [TestMethod]
    public async Task InlineCDataKeepsMarkdownCodeIndentation()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                var panel = Render(
                    "<pclcontrols:MyMarkdown><![CDATA[    **literal**]]></pclcontrols:MyMarkdown>");
                var markdown = (MyMarkdown)panel.Children.Single();
                Assert.HasCount(1, markdown.GetLogicalDescendants().OfType<MarkdownCodeBlock>());
                Assert.AreEqual("**literal**", Read(markdown));
            },
            CancellationToken.None);
    }

    [TestMethod]
    public async Task HomepagePreservesMarkdownAttributesAndIndentedBody()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                var panel = Render(
                    """
                    <pclcontrols:MyMarkdown Text="更新 **#42**" Repository="owner/repo" Margin="5" Tag="news" />
                    <pclcontrols:MyMarkdown IsGitHubIssue="True">
                        <![CDATA[
                        {literal}
                        **第二行**

                        ```
                        if (ok)
                            return;
                        ```
                        ]]>
                    </pclcontrols:MyMarkdown>
                    """);

                var title = (MyMarkdown)panel.Children[0];
                Assert.AreEqual("news", title.Tag);
                Assert.AreEqual(new Thickness(5), title.Margin);
                Assert.AreEqual("更新 #42", Read(title));
                Assert.IsTrue(
                    title.GetLogicalDescendants().OfType<MarkdownText>().Single().IsTabStop);
                title.Repository = null;
                Assert.IsFalse(
                    title.GetLogicalDescendants().OfType<MarkdownText>().Single().IsTabStop);

                var body = (MyMarkdown)panel.Children[1];
                Assert.AreEqual("{literal}\n第二行\nif (ok)\n    return;", Read(body));
                body.IsGitHubIssue = false;
                Assert.AreEqual("{literal} 第二行\nif (ok)\n    return;", Read(body));
                body.Text = "新的 `内容`";
                Assert.AreEqual("新的 内容", Read(body));
                body.Text = "";
                Assert.IsEmpty(body.GetLogicalDescendants().OfType<MarkdownView>());
            },
            CancellationToken.None);
    }

    [TestMethod]
    public async Task CardFollowsDisclosureHeightWithoutASecondTransition()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                Application.Current!.Styles.Add(new FluentTheme());
                var markdown = new MyMarkdown
                {
                    Margin = new Thickness(0, 40, 0, 0),
                    Text = "<details open><summary>日志</summary>第一行<br>第二行</details>"
                };
                var card = new MyCard
                {
                    Children =
                    {
                        markdown
                    }
                };
                var window = new Window
                {
                    Content = new StackPanel
                    {
                        Children =
                        {
                            card
                        }
                    },
                    Width = 400,
                    Height = 300
                };
                try
                {
                    AnimationService.Speed = 1;
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    var expandedHeight = card.Bounds.Height;
                    var disclosure = markdown
                        .GetLogicalDescendants()
                        .OfType<MarkdownDisclosure>()
                        .Single();

                    disclosure.Expanded = false;
                    window.UpdateLayout();
                    Assert.IsTrue(card.Bounds.Height < expandedHeight);
                    Assert.AreEqual(markdown.DesiredSize.Height, card.Bounds.Height);
                    disclosure.Expanded = true;
                    window.UpdateLayout();
                    Assert.AreEqual(expandedHeight, card.Bounds.Height);
                    Assert.IsTrue(card.UseAnimation);
                }
                finally
                {
                    window.Close();
                    AnimationService.ResetSpeed();
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    public async Task SelectAllOnlyAffectsTheFocusedMarkdown()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                Application.Current!.Styles.Add(new FluentTheme());
                var panel = Render(
                    """
                    <pclcontrols:MyMarkdown Text="公告" />
                    <pclcontrols:MyMarkdown>第一段

                    第二段</pclcontrols:MyMarkdown>
                    """);
                var window = new Window
                {
                    Content = panel
                };
                try
                {
                    window.Show();
                    var views = panel.GetLogicalDescendants().OfType<MarkdownView>().ToArray();
                    Assert.IsTrue(
                        views[1].GetLogicalDescendants().OfType<MarkdownText>().First().Focus());
                    var keys = Application.Current.PlatformSettings!.HotkeyConfiguration;
                    var modifier = keys.CommandModifiers == KeyModifiers.Meta
                        ? RawInputModifiers.Meta
                        : RawInputModifiers.Control;
                    window.KeyPress(Key.A, modifier, default, null);
                    window.KeyRelease(Key.A, modifier, default, null);

                    Assert.AreEqual("", views[0].SelectedText);
                    Assert.AreEqual("第一段\n第二段", views[1].SelectedText.ReplaceLineEndings("\n"));
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    [DataRow("""<pclcontrols:MyMarkdown Source="https://example.org/home.md" />""")]
    [DataRow("<pclcontrols:MyMarkdown><TextBlock /></pclcontrols:MyMarkdown>")]
    [DataRow("""<pclcontrols:MyMarkdown Text="标题">正文</pclcontrols:MyMarkdown>""")]
    public void MarkdownRequiresOneTextSource(string fragment)
    {
        var axaml =
            $"""<StackPanel xmlns:pclcontrols="using:PCL.UI.Controls">{fragment}</StackPanel>""";
        Assert.IsFalse(AvaloniaXamlValidator.Validate(axaml).IsValid);
    }

    private static StackPanel Render(string children)
    {
        var axaml =
            $"""<StackPanel xmlns="https://github.com/avaloniaui">{children}</StackPanel>""";
        var page = HomepageAvaloniaRenderer.Render(axaml);
        Assert.IsNotNull(page.Root, page.Error);
        return (StackPanel)page.Root;
    }

    private static string Read(MyMarkdown control)
    {
        var view = control.GetLogicalDescendants().OfType<MarkdownView>().Single();
        view.SelectAll();
        return view.SelectedText.ReplaceLineEndings("\n");
    }
}