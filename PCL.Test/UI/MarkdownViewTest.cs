using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Controls.Markdown;
using PCL.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class MarkdownViewTest
{
    [TestMethod]
    public void FailedLinkResolutionFallsBackOnlyForItsParagraph()
    {
        var document = MarkdownParser.Parse(
            "**上文**\n\n[详情](https://example.org)\n\n*下文*",
            false,
            out var source);
        var link = document.Descendants<LinkInline>().Single();
        link.GetDynamicUrl = () => throw new InvalidOperationException();
        var view = new MarkdownView();
        view.Content = new MarkdownBlockRenderer(view, null, source).Render(document);
        view.SelectAll();
        Assert.AreEqual(
            "上文\n[详情](https://example.org)\n下文",
            view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void IssueKeepsSingleLineBreaksWithoutChangingReleaseNotes()
    {
        const string source = "第一行\r\n第二行  \r\n第三行<br>第四行";

        Assert.AreEqual("第一行 第二行\n第三行\n第四行", Read(Text(source).Single()));
        Assert.AreEqual("第一行\n第二行\n第三行\n第四行", Read(Text(source, true).Single()));
    }

    [TestMethod]
    public void HeadingAndNestedFormattingKeepTheirSizeAndReadableText()
    {
        var blocks = Text("## C#\n\n**[标题与 *链接*](https://example.org/a(b))**，H<sub>2</sub>O");
        Assert.AreEqual("C#", Read(blocks[0]));
        Assert.AreEqual("标题与 链接，H2O", Read(blocks[1]));
        var runs = blocks[1].Inlines!.OfType<Run>().ToArray();
        Assert.AreEqual(blocks[1].FontSize, runs[0].FontSize);
        Assert.AreEqual(FontWeight.Bold, runs[1].FontWeight);
        Assert.AreEqual(FontStyle.Italic, runs[1].FontStyle);
        Assert.AreEqual(
            (0, "标题与 链接".Length),
            blocks[1].LinkRanges(0, "标题与 链接，H2O".Length).Single());
        Assert.AreEqual(
            BaselineAlignment.Subscript,
            runs.Single(r => r.Text == "2").BaselineAlignment);
        Assert.AreEqual(blocks[1].FontSize, runs[^1].FontSize);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task InlineCodeUsesTheMonospaceFamilyAtBodySizeAndCopiesWithoutDelimiters()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                var view = new MarkdownView("打开 `设置 → 关于` 或 <kbd>Settings</kbd>。");
                var monospace = new FontFamily("Test Mono");
                view.Resources["LaunchMonospaceFontFamily"] = monospace;
                var block = view.GetLogicalDescendants().OfType<MarkdownText>().Single();

                block.SelectionStart = "打开 ".Length;
                block.SelectionEnd = "打开 设置 → 关于 或 Settings".Length;

                Assert.AreEqual("设置 → 关于 或 Settings", block.SelectedText);
                foreach (var run in block.Inlines!.OfType<Run>())
                {
                    Assert.AreEqual(block.FontSize, run.FontSize);
                    var expected = run.Text is "设置 → 关于" or "Settings"
                        ? monospace
                        : block.FontFamily;
                    Assert.AreEqual(expected, run.FontFamily);
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task SelectAllAndCopyFromTitleCopyTheWholeMarkdownBody()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        var copied = await session.Dispatch(
            async () =>
            {
                Application.Current!.Styles.Add(new FluentTheme());
                var title = new SelectableTextBlock
                {
                    Text = "反馈详情"
                };
                var host = new StackPanel
                {
                    Children =
                    {
                        title,
                        new MarkdownView("第一段\n\n第二段 `code`")
                    }
                };
                MarkdownContent.ConfigureHost(host);
                var window = new Window
                {
                    Content = host
                };
                try
                {
                    window.Show();
                    Assert.IsTrue(title.Focus());
                    var keys = Application.Current.PlatformSettings!.HotkeyConfiguration;
                    var modifier = keys.CommandModifiers == KeyModifiers.Meta
                        ? RawInputModifiers.Meta
                        : RawInputModifiers.Control;
                    foreach (var key in new[]
                             {
                                 Key.A,
                                 Key.C
                             })
                    {
                        window.KeyPress(key, modifier, default, null);
                        window.KeyRelease(key, modifier, default, null);
                    }

                    return await window.Clipboard!.TryGetTextAsync();
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);

        Assert.AreEqual("第一段\n第二段 code", copied?.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void FullSelectionKeepsChecklistStateTableRowsAndCodeInReadingOrder()
    {
        var view = new MarkdownView(
            """
            ### 更新

            - [x] 打开 [设置](https://example.org)
            - [ ] 检查 `Updates`

            | 名称 | 值 |
            | --- | --- |
            | 版本 | 3 |

            ```cs
            if (ok)
                return;
            ```
            """);

        view.SelectAll();

        Assert.AreEqual(
            "更新\n[x] 打开 设置\n[ ] 检查 Updates\n名称\t值\n版本\t3\nif (ok)\n    return;",
            view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void SelectionAcrossParagraphsCopiesOnlyTheSelectedParts()
    {
        var view = new MarkdownView("甲乙丙\n\n**中间**\n\n丁戊己");
        var blocks = view.GetLogicalDescendants().OfType<MarkdownText>().ToArray();

        blocks[0].SelectionStart = 3;
        blocks[0].SelectionEnd = 1;
        blocks[1].SelectAll();
        blocks[2].SelectionEnd = 2;

        Assert.AreEqual("乙丙\n中间\n丁戊", view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void LinkUnderlinesIncludeSpacesAndStopAtLineAndLinkBoundaries()
    {
        var text = Text("See [Releases **page** here](https://example.org) now.").Single();
        var start = "See ".Length;
        var wrap = "See Releases page ".Length;

        Assert.AreEqual((start, "Releases page".Length), text.LinkRanges(0, wrap - 1).Single());
        Assert.AreEqual(
            (wrap, "here".Length),
            text.LinkRanges(wrap, wrap + "here now.".Length).Single());
    }

    [TestMethod]
    public void StrikethroughKeepsLiteralDelimitersInsideCode()
    {
        var text = Text("~旧版~、~~弃用~~ 和 `~示例~`").Single();
        Assert.AreEqual("旧版、弃用 和 ~示例~", Read(text));
        var struck = text.Inlines!.OfType<Run>().Where(run => run.TextDecorations?.Count > 0);
        Assert.AreSequenceEqual(
            [
                "旧版",
                "弃用"
            ],
            [.. struck.Select(run => run.Text)]);
    }

    [TestMethod]
    public void NestedTaskListAndAlertPreserveOnlyTheVisibleText()
    {
        var blocks = Text(
            """
            - [x] 下载
              - [ ] 安装

            > [!WARNING]
            > 请先备份。
            """);
        Assert.AreSequenceEqual(
            [
                "下载",
                "安装",
                "请先备份。"
            ],
            [.. blocks.Select(Read)]);
    }

    [TestMethod]
    [DataRow("- [x] Done", "[x] Done")]
    [DataRow("3. [x] one\n4. [ ] two", "3. [x] one\n4. [ ] two")]
    [DataRow("1. - A\n   - B\n2. - C\n   - D", "1. - A\n   - B\n2. - C\n   - D")]
    [DataRow(
        "- [x] see\n  ![widget](https://example.org/i.png)\n- [ ] other",
        "[x] see\n[ ] other")]
    public void SelectAllIncludesListMarkersAcrossNestedContent(string source, string expected)
    {
        var view = new MarkdownView(source);
        view.SelectAll();
        Assert.AreEqual(expected, view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void PartOfATaskDoesNotCopyItsMarker()
    {
        var view = new MarkdownView("- [x] Open settings");
        var block = view.GetLogicalDescendants().OfType<MarkdownText>().Single();
        block.SelectionEnd = 4;
        Assert.AreEqual("Open", view.SelectedText);
    }

    [TestMethod]
    public void MixedListsKeepParentNumberingAndNestedTaskIndentationWhenCopied()
    {
        var view = new MarkdownView(
            """
            1. 工具
               - Git
               - 编辑器
            2. 更新
               - [x] 后端
                 - [ ] 测试
               - [ ] 前端
            """);
        view.SelectAll();

        Assert.AreEqual(
            """
                1. 工具
                   - Git
                   - 编辑器
                2. 更新
                   [x] 后端
                     [ ] 测试
                   [ ] 前端
                """.ReplaceLineEndings("\n"),
            view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void AlertHeadersAllowExplicitLineBreaksAndLeaveCodeAlone()
    {
        var view = new MarkdownView(
            """
            > [!NOTE]\
            > 提示

            > [!TIP]
            > 建议

            > [!IMPORTANT]\
            > 重要

            > [!WARNING]\
            > 警告

            > [!CAUTION]\
            > 注意

            ```
            > [!NOTE]\
            ```
            """);
        var alerts = view.GetLogicalDescendants().OfType<MarkdownAlert>().ToArray();
        Assert.AreSequenceEqual(
            [
                "提示",
                "建议",
                "重要",
                "警告",
                "注意"
            ],
            [
                .. alerts
                    .Select(a => Read(a.GetLogicalDescendants().OfType<MarkdownText>().Single()))
            ]);
        var code = view
            .GetLogicalDescendants()
            .OfType<MarkdownCodeBlock>()
            .Single()
            .GetLogicalDescendants()
            .OfType<SelectableTextBlock>()
            .Single();
        code.SelectAll();
        Assert.AreEqual("> [!NOTE]\\", code.SelectedText);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task AlertsAndCodeFollowTheSameApplicationBrushAcrossThemes()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                var app = Application.Current!;
                var source = new Uri("avares://PCL.Launcher/UI/Theming/ThemeConstants.axaml");
                app.Resources.MergedDictionaries.Add(
                    new ResourceInclude(source)
                    {
                        Source = source
                    });
                var view = new MarkdownView(
                    """
                    > [!TIP]
                    > 提示内容

                    ```diff
                    +added
                    ```
                    """);
                var window = new Window
                {
                    Content = view,
                    RequestedThemeVariant = ThemeVariant.Light
                };
                try
                {
                    window.Show();
                    var title = view
                        .GetLogicalDescendants()
                        .OfType<MarkdownAlert>()
                        .Single()
                        .GetLogicalDescendants()
                        .OfType<SelectableTextBlock>()
                        .First();
                    var added = view
                        .GetLogicalDescendants()
                        .OfType<MarkdownCodeBlock>()
                        .Single()
                        .GetLogicalDescendants()
                        .OfType<SelectableTextBlock>()
                        .Single()
                        .Inlines!
                        .OfType<Run>()
                        .Single(run => run.Text == "+added");

                    Assert.IsTrue(
                        app.TryGetResource(
                            "ColorBrushTextGreen",
                            ThemeVariant.Light,
                            out var light));
                    Assert.AreSame(light, title.Foreground);
                    Assert.AreSame(light, added.Foreground);
                    window.RequestedThemeVariant = ThemeVariant.Dark;
                    Assert.IsTrue(
                        app.TryGetResource("ColorBrushTextGreen", ThemeVariant.Dark, out var dark));
                    Assert.AreNotEqual(
                        ((ISolidColorBrush)light!).Color,
                        ((ISolidColorBrush)dark!).Color);
                    Assert.AreSame(dark, title.Foreground);
                    Assert.AreSame(dark, added.Foreground);
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    public void SelectionSkipsUnopenedTablesCodeAndNestedDisclosures()
    {
        var view = new MarkdownView(
            """
            <details><summary>摘要</summary >

            | A | B |
            |---|---|
            | x | y |

            ~~~cs
            hidden
            ~~~

            <details open><summary>内层</summary>正文</details>
            </details >

            结尾
            """);
        view.SelectAll();
        Assert.AreEqual("摘要\n结尾", view.SelectedText.ReplaceLineEndings("\n"));
        var disclosure = view.GetLogicalDescendants().OfType<MarkdownDisclosure>().First();
        disclosure.Expanded = true;
        view.SelectAll();
        Assert.AreEqual(
            "摘要\nA\tB\nx\ty\nhidden\n内层\n正文\n结尾",
            view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void DisclosureSeparatesInlineAndMultilineBodiesFromFollowingText()
    {
        var view = new MarkdownView(
            """
            <details><summary>**更多**</summary>隐藏</details>
            正文

            <details open>
            <summary class="title">日志</summary>

            消息
            </details>
            """);
        var disclosures = view.GetLogicalDescendants().OfType<MarkdownDisclosure>().ToArray();
        Assert.HasCount(2, disclosures);
        Assert.IsFalse(disclosures[0].Expanded);
        Assert.IsTrue(disclosures[1].Expanded);
        view.SelectAll();
        Assert.AreEqual("更多\n正文\n日志\n消息", view.SelectedText.ReplaceLineEndings("\n"));

        disclosures[0].Expanded = true;
        disclosures[1].Expanded = false;
        view.SelectAll();
        Assert.AreEqual("更多\n隐藏\n正文\n日志", view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DisclosureKeepsTheSummaryInPlaceWhenPressedAndToggled()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                Application.Current!.Styles.Add(new FluentTheme());
                using var suspended = AnimationService.SuspendControl();
                var view = new MarkdownView("<details><summary>更多信息</summary>折叠内容</details>\n后续段落");
                var window = new Window
                {
                    Content = view,
                    Width = 600,
                    Height = 240
                };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    var blocks =
                        view.GetLogicalDescendants().OfType<SelectableTextBlock>().ToArray();
                    var summary = blocks[0];
                    var body = blocks[1];
                    var next = blocks[2];
                    var origin = summary.TranslatePoint(default, window)!.Value;
                    var top = next.TranslatePoint(default, window)!.Value.Y;
                    var point = origin + new Vector(10, 10);
                    window.MouseMove(point);
                    window.MouseDown(point, MouseButton.Left);
                    Assert.AreEqual(origin, summary.TranslatePoint(default, window)!.Value);
                    window.MouseUp(point, MouseButton.Left);
                    window.UpdateLayout();
                    Assert.IsTrue(body.IsEffectivelyVisible);
                    Assert.AreEqual(origin, summary.TranslatePoint(default, window)!.Value);
                    Assert.IsTrue(next.TranslatePoint(default, window)!.Value.Y > top);

                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                    window.UpdateLayout();
                    Assert.IsFalse(body.IsEffectivelyVisible);
                    Assert.AreEqual(top, next.TranslatePoint(default, window)!.Value.Y);
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    public void InlineCodeAndCommentsDoNotCreateImagesOrLinks()
    {
        var block = Text("`![img](https://example.org/x) #123`<!-- comment -->").Single();
        Assert.AreEqual("![img](https://example.org/x) #123", Read(block));
        Assert.IsFalse(block.IsTabStop);
    }

    [TestMethod]
    public void ScreenshotsOnTheirOwnLineKeepSurroundingIssueText()
    {
        const string issue = """
                             <!-- 描述 -->见下图
                             <img alt="截图" src="https://example.org/image.png">
                             点击安装
                             重新打开
                             """;
        var view = new MarkdownView(issue, true);
        var panel =
            view.GetLogicalDescendants().OfType<MarkdownImage>().Single().Parent as StackPanel;
        Assert.IsNotNull(panel);
        Assert.AreEqual("见下图", Read((MarkdownText)panel.Children[0]));
        Assert.AreEqual("点击安装\n重新打开", Read((MarkdownText)panel.Children[2]));
    }

    [TestMethod]
    public void GithubReferencesUseTheCurrentRepositoryOnlyForUnqualifiedNumbers()
    {
        var matches = MarkdownParser
            .ReferencePattern()
            .Matches("mail@example.org #42 @author owner/repo#14 file_name#57")
            .ToArray();
        Assert.HasCount(3, matches);
        Assert.IsNull(MarkdownParser.ReferenceUrl(matches[0], null));
        Assert.AreEqual(
            "https://github.com/foo/bar/issues/42",
            MarkdownParser.ReferenceUrl(matches[0], "foo/bar"));
        Assert.AreEqual(
            "https://github.com/author",
            MarkdownParser.ReferenceUrl(matches[1], "foo/bar"));
        Assert.AreEqual(
            "https://github.com/owner/repo/issues/14",
            MarkdownParser.ReferenceUrl(matches[2], "foo/bar"));
    }

    [TestMethod]
    public void GithubScreenshotAttributesDecodeEntitiesAndRespectQuotes()
    {
        var attributes = MarkdownParser.Attributes(
            """<img WIDTH="450" alt='a src="fake"' src="https://example.org/file?x=1&amp;y=2" />""");
        Assert.AreEqual("450", attributes["width"]);
        Assert.AreEqual("https://example.org/file?x=1&y=2", attributes["src"]);
    }

    [TestMethod]
    [DataRow("file:///tmp/a")]
    [DataRow("avares://PCL.Launcher/Assets/file")]
    [DataRow("local.png")]
    [DataRow("javascript:alert(1)")]
    public void NonWebDestinationsAreNotInteractive(string destination)
    {
        Assert.IsNull(MarkdownParser.WebAddress(destination));
        Assert.IsFalse(Text($"[标签]({destination})").Single().IsTabStop);
    }

    [TestMethod]
    public void DisclosuresKeepNestedBlocksAndLiteralClosingTagsInFences()
    {
        var document = MarkdownParser.Parse(
            """
            <details open><summary>诊断</summary>

            <details>
            <summary>日志</summary>

            ~~~log
              first

            </details>
            ~~~

            </details>
            </details>

            结束
            """,
            true);
        var outer = document.OfType<MarkdownParser.Details>().Single();
        Assert.IsTrue(outer.Open);
        var inner = outer.OfType<MarkdownParser.Details>().Single();
        Assert.IsFalse(inner.Open);
        Assert.AreEqual(
            "  first\n\n</details>",
            inner.OfType<FencedCodeBlock>().Single().Lines.ToString().ReplaceLineEndings("\n"));
        Assert.AreEqual(
            "结束",
            document.OfType<ParagraphBlock>().Single().Inline!.FirstChild!.ToString());
    }

    [TestMethod]
    public void ClosingDisclosureAtEndOfLineKeepsNextParagraphVisible()
    {
        var document = MarkdownParser.Parse(
            """
            <details><summary>日志</summary>
            错误信息</details>
            解决方法
            """,
            true);
        Assert.AreEqual(
            "解决方法",
            document.OfType<ParagraphBlock>().Single().Inline!.FirstChild!.ToString());
    }

    [TestMethod]
    public void DuplicateHeadingIdsAndFootnotesPreserveEachDestination()
    {
        var view = new MarkdownView("## 标题\n\n## 标题\n\n见注[^n]和[^n]。\n\n[^n]: 详细内容");
        Assert.AreNotSame(view.Anchors["标题"].Target, view.Anchors["标题-1"].Target);
        Assert.IsTrue(view.Anchors.ContainsKey("fn:1"));
        Assert.AreEqual(2, view.Anchors["fnref:1"].Offset);
        Assert.AreEqual(6, view.Anchors["fnref:2"].Offset);
    }

    private static string? Read(SelectableTextBlock block)
    {
        block.SelectAll();
        return block.SelectedText;
    }

    private static MarkdownText[] Text(string input, bool issue = false)
    {
        return
        [
            .. new MarkdownView(input, issue, "foo/bar")
                .GetLogicalDescendants()
                .OfType<MarkdownText>()
        ];
    }
}