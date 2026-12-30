using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls.Markdown;

namespace PCL.Test.UI;

[TestClass]
public sealed class MarkdownCodeBlockTest
{
    [TestMethod]
    [DoNotParallelize]
    [DataRow("Java", "synchronized String label() { return \"示例\"; }", "synchronized")]
    [DataRow("rs", "pub fn run() -> i32 { 42 }", "fn")]
    [DataRow("SQL", "SELECT name FROM entries WHERE id = 3", "SELECT")]
    [DataRow("cpp", "class Player { public: void jump() {} };", "class")]
    [DataRow("kotlin", "data class User(val name: String, val age: Int)", "data")]
    [DataRow(
        "javascript",
        "async function fetchUser(id) { return await fetch(`/users/${id}`); }",
        "async")]
    [DataRow(
        "ts",
        "type Result<T> = { success: true; data: T } | { success: false; error: string };",
        "type")]
    [DataRow("cs", "public record User(string Name, int Age);", "record")]
    [DataRow("go", "type User struct { Name string; Age int }", "struct")]
    [DataRow("C", "#include <stdio.h>\nint main(void) { printf(\"Hello\"); return 0; }", "return")]
    public async Task LanguageSpecificKeywordsFollowThemeChanges(
        string language,
        string code,
        string keyword)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                var block = new MarkdownCodeBlock(code, language)
                {
                    Resources =
                    {
                        ["ColorBrush2"] = Brushes.Blue
                    }
                };
                var window = new Window
                {
                    Content = block
                };
                try
                {
                    window.Show();
                    var text = block.GetLogicalDescendants().OfType<SelectableTextBlock>().Single();
                    var word = text.Inlines!.OfType<Run>().Single(run => run.Text == keyword);
                    Assert.AreEqual(Brushes.Blue, word.Foreground);
                    block.Resources["ColorBrush2"] = Brushes.Red;
                    Assert.AreEqual(Brushes.Red, word.Foreground);
                    text.SelectAll();
                    Assert.AreEqual(code, text.SelectedText);
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    public void HighlightingAndWrappingPreserveSelectedSource()
    {
        const string code = "\tvar msg = \"🌱\\n\\\"ok\\\"\";  // 注释\r\n\r\n    return msg;\n";
        var block = new MarkdownCodeBlock(code, "csharp");
        var text = block.GetLogicalDescendants().OfType<SelectableTextBlock>().Single();
        var scroll = block.GetLogicalDescendants().OfType<ScrollViewer>().Single();
        var wrap = block
            .GetLogicalDescendants()
            .OfType<ContentControl>()
            .Select(host => host.Content)
            .OfType<MarkdownCodeAction>()
            .Single(action => action.TextKey == "Markdown.Code.Wrap");

        wrap.Command.Execute(null);
        Assert.AreEqual(TextWrapping.Wrap, text.TextWrapping);
        Assert.AreEqual(ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
        text.SelectAll();
        Assert.AreEqual(code, text.SelectedText);
        wrap.Command.Execute(null);
        Assert.AreEqual(TextWrapping.NoWrap, text.TextWrapping);
        Assert.AreEqual(ScrollBarVisibility.Auto, scroll.HorizontalScrollBarVisibility);
        Assert.AreEqual(code, text.SelectedText);
    }

    [TestMethod]
    public void DenseCodeRemainsSelectableThroughTheLastToken()
    {
        var code = $"{string.Concat(Enumerable.Repeat("true,", 2_000))}false";
        var block = new MarkdownCodeBlock(code, "json");
        var text = block.GetLogicalDescendants().OfType<SelectableTextBlock>().Single();

        text.SelectAll();
        Assert.AreEqual(code, text.SelectedText);
    }

    [TestMethod]
    public void VerticalPagingRemainsAvailableToTheDocument()
    {
        var block = new MarkdownCodeBlock("text", null);
        var scroll = block.GetLogicalDescendants().OfType<ScrollViewer>().Single();
        var down = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.PageDown
        };

        scroll.RaiseEvent(down);

        Assert.IsFalse(down.Handled);
    }
}