using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls.Markdown;

namespace PCL.Test.UI;

[TestClass]
public sealed class MarkdownTableTest
{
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