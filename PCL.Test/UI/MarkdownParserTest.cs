using System.Linq;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls.Markdown;

namespace PCL.Test.UI;

[TestClass]
public sealed class MarkdownParserTest
{
    [TestMethod]
    [DataRow("<details></details>正文")]
    [DataRow("<details><summary>日志</summary>隐藏</details> 正文")]
    [DataRow("<details>\r\n隐藏\r\n</details>  <!-- end -->\r\n\r\n正文")]
    [DataRow("<details>\n隐藏</DETAILS>   \n正文")]
    public void ClosingTagKeepsTrailingTextOutsideDisclosure(string source)
    {
        var document = MarkdownParser.Parse(source, true, out var normalized);

        var paragraph = document.OfType<ParagraphBlock>().Single();
        Assert.AreEqual("正文", paragraph.Inline!.FirstChild!.ToString());
        Assert.AreEqual("正文", normalized[paragraph.Span.Start..(paragraph.Span.End + 1)]);
    }

    [TestMethod]
    public void InlineNestedDisclosureClosesOnlyItsOwnBody()
    {
        var document = MarkdownParser.Parse(
            """
            <details open><summary>诊断信息</summary>

            <details><summary>日志</summary>详细日志</details>
            处理建议
            </details>
            正文
            """,
            true);

        var outer = document.OfType<MarkdownParser.Details>().Single();
        Assert.IsTrue(outer.Open);
        Assert.IsFalse(outer.OfType<MarkdownParser.Details>().Single().Open);
        Assert.AreEqual(
            "处理建议",
            outer.OfType<ParagraphBlock>().Last().Inline!.FirstChild!.ToString());
        Assert.AreEqual(
            "正文",
            document.OfType<ParagraphBlock>().Single().Inline!.FirstChild!.ToString());
    }

    [TestMethod]
    public void CodeAndEscapesDoNotTerminateDisclosure()
    {
        var document = MarkdownParser.Parse(
            """
            <details>
            <summary>标签示例</summary>

            `示例
            </details>
            结束`

                </details>

            \</details>

            仍然折叠
            </details>
            正文
            """,
            false);

        var details = document.OfType<MarkdownParser.Details>().Single();
        Assert.AreEqual("示例 </details> 结束", details.Descendants<CodeInline>().Single().Content);
        Assert.AreEqual("</details>", details.OfType<CodeBlock>().Single().Lines.ToString());
        Assert.AreEqual(
            "仍然折叠",
            details.OfType<ParagraphBlock>().Last().Inline!.FirstChild!.ToString());
    }

    [TestMethod]
    public void ClosingTagPreservesTheContainingListItemAndQuote()
    {
        var document = MarkdownParser.Parse(
            "> 1. <details><summary>日志</summary>隐藏</details> 说明\n> 2. 下一项",
            true);

        var list = document.OfType<QuoteBlock>().Single().OfType<ListBlock>().Single();
        Assert.HasCount(2, list);
        var first = list.OfType<ListItemBlock>().First();
        Assert.IsInstanceOfType<MarkdownParser.Details>(first[0]);
        Assert.AreEqual(
            "说明",
            first.OfType<ParagraphBlock>().Single().Inline!.FirstChild!.ToString());
    }

    [TestMethod]
    public void ClosingTagImmediatelyAfterTableEndsDisclosure()
    {
        var document = MarkdownParser.Parse(
            """
            <details><summary>日志</summary>

            | 时间 | 状态 |
            | --- | --- |
            | 10:00 | 成功 |
            </details>
            正文
            """,
            true);

        var table = document.OfType<MarkdownParser.Details>().Single().OfType<Table>().Single();
        Assert.HasCount(2, table);
        Assert.AreEqual(
            "正文",
            document.OfType<ParagraphBlock>().Single().Inline!.FirstChild!.ToString());
    }

    [TestMethod]
    public void FootnoteDisclosureKeepsParagraphsListsAndCodeInsideAndBacklinksOutside()
    {
        const string source = """
                              详情[^log]和补充[^log]，另见[^note]。

                              [^log]: <details><summary>日志</summary>

                                  第一段

                                  - 启动
                                    - 失败

                                  ~~~log
                                  </details>
                                  ~~~

                                  第二段
                                  </details>
                                  处理建议

                              [^note]: 其他说明
                              """;

        var document = MarkdownParser.Parse(source, true, out var normalized);
        Assert.AreEqual(source, normalized);
        var notes = document.Descendants<Footnote>().ToArray();
        Assert.HasCount(2, notes);
        var details = notes[0].OfType<MarkdownParser.Details>().Single();
        Assert.AreEqual(
            "第二段",
            details.OfType<ParagraphBlock>().Last().Inline!.FirstChild!.ToString());
        Assert.HasCount(2, details.Descendants<ListBlock>().ToArray());
        Assert.AreEqual("</details>", details.OfType<FencedCodeBlock>().Single().Lines.ToString());
        var outside = notes[0].OfType<ParagraphBlock>().Single().Inline!;
        Assert.AreEqual("处理建议", outside.FirstChild!.ToString());
        Assert.HasCount(2, outside.OfType<FootnoteLink>().Where(l => l.IsBackLink).ToArray());
    }

    [TestMethod]
    [DataRow("- ", "      ")]
    [DataRow("1. ", "       ")]
    public void ListStartingOnFootnoteDefinitionLineKeepsDisclosureBody(
        string marker,
        string indent)
    {
        var document = MarkdownParser.Parse(
            $"正文[^log]\n\n[^log]: {marker}<details><summary>日志</summary>\n\n"
            + $"{indent}隐藏\n{indent}</details> 处理建议",
            true);

        var note = document.Descendants<Footnote>().Single();
        var item = note.Descendants<ListItemBlock>().Single();
        var details = item.OfType<MarkdownParser.Details>().Single();
        Assert.AreEqual("隐藏", details.Descendants<LiteralInline>().Last().ToString());
        Assert.AreEqual(
            "处理建议",
            item.OfType<ParagraphBlock>().Single().Inline!.FirstChild!.ToString());
        Assert.IsTrue(
            note.OfType<ParagraphBlock>().Single().Inline!
                .OfType<FootnoteLink>()
                .Single()
                .IsBackLink);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("处理建议")]
    public void SingleLineFootnoteDisclosureLeavesItsBacklinkVisible(string trailing)
    {
        var document = MarkdownParser.Parse(
            $"正文[^log]\n\n[^log]: <details><summary>日志</summary>隐藏</details>{trailing}",
            false);
        var note = document.Descendants<Footnote>().Single();
        var details = note.OfType<MarkdownParser.Details>().Single();
        var outside = note.OfType<ParagraphBlock>().Single().Inline!;

        Assert.AreEqual("隐藏", details.Descendants<LiteralInline>().Last().ToString());
        Assert.AreEqual(trailing, string.Concat(outside.OfType<LiteralInline>()));
        Assert.IsTrue(outside.OfType<FootnoteLink>().Single().IsBackLink);
    }

    [TestMethod]
    public void UnknownAlertKeepsItsHeaderAsAnOrdinaryQuote()
    {
        var document = MarkdownParser.Parse("> [!BUG]\n> 说明\n\n> [!Tip]\\\n> 建议", true);

        var quote = document.OfType<QuoteBlock>().First();
        Assert.IsNotInstanceOfType<AlertBlock>(quote);
        Assert.AreEqual("[!BUG]说明", string.Concat(quote.Descendants<LiteralInline>()));
        Assert.AreEqual("Tip", document.OfType<AlertBlock>().Single().Kind.ToString());
    }
}