using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls.Markdown;

namespace PCL.Test.UI;

[TestClass]
public sealed class MarkdownTableTest
{
    [TestMethod]
    public void CopyPreservesEmptyCellsAndRowBoundaries()
    {
        var view = new MarkdownView(
            """
            | Foo | Bar | Baz |
            | --- | --- | --- |
            | x | | z |
            | | y | z |
            | | | |
            | x | y | |
            """);
        view.SelectAll();
        Assert.AreEqual(
            "Foo\tBar\tBaz\nx\t\tz\n\ty\tz\n\t\t\nx\ty\t",
            view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void PartialSelectionKeepsOnlyTheCellsBetweenItsEndpoints()
    {
        var view = new MarkdownView("| Foo | Bar | Baz |\n| --- | --- | --- |\n| | one | two |");
        var blocks = view.GetLogicalDescendants().OfType<MarkdownText>().ToArray();
        blocks[1].SelectionStart = 1;
        blocks[1].SelectionEnd = 3;
        blocks[2].SelectAll();
        blocks.Single(b => b.Inlines!.Text == "one").SelectionEnd = 2;
        Assert.AreEqual("ar\tBaz\n\ton", view.SelectedText.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task FractionalScalingKeepsScrollbarBelowTheTableOnlyWhenNeeded()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                Application.Current!.Styles.Add(new FluentTheme());
                var view = new MarkdownView(
                    """
                    | Left | Center | Right |
                    | :--- | :---: | ---: |
                    | Apple | Banana | 100 |
                    | Mango | Watermelon | 300 |
                    """);
                var window = new Window
                {
                    Content = view,
                    Width = 560,
                    Height = 300
                };
                try
                {
                    window.Show();
                    window.SetRenderScaling(1.5);
                    window.UpdateLayout();
                    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
                    var bar = scroll
                        .GetVisualDescendants()
                        .OfType<ScrollBar>()
                        .Single(item => item.Orientation == Orientation.Horizontal);
                    Assert.IsFalse(bar.IsVisible);

                    view.Width = 180;
                    window.UpdateLayout();
                    Assert.IsTrue(bar.IsVisible);
                    Assert.IsGreaterThan(scroll.Viewport.Width, scroll.Extent.Width);
                    Assert.AreEqual(
                        scroll.Bounds.Height,
                        scroll.Viewport.Height + bar.Bounds.Height,
                        0.01);

                    view.Width = 560;
                    window.UpdateLayout();
                    Assert.IsFalse(bar.IsVisible);
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }
}