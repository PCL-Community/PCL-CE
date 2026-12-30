using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Navigation;

namespace PCL.Test.Navigation;

[TestClass]
public sealed class PageViewportTest
{
    [TestMethod]
    public void PreparingAnotherPageKeepsTheOutgoingPageVisibleAndInControlOfLayout()
    {
        var outgoing = new Border
        {
            Height = 40
        };
        var incoming = new Border
        {
            Height = 120
        };
        var viewport = new PageViewport
        {
            Content = outgoing
        };
        viewport.Prepare(incoming);
        viewport.Prepare(incoming);

        viewport.Measure(new Size(300, 200));
        Assert.AreSame(outgoing, viewport.GetVisualChildren().Single());
        Assert.AreEqual(40d, viewport.DesiredSize.Height);

        viewport.Content = incoming;
        viewport.Measure(new Size(300, 200));
        Assert.AreEqual(120d, viewport.DesiredSize.Height);
        Assert.IsNull(outgoing.Parent);
        Assert.IsNull(outgoing.GetVisualParent());
    }

    [TestMethod]
    public void EvictionReleasesPreparedPagesWithoutDetachingTheVisiblePageEarly()
    {
        var viewport = new PageViewport();
        var visible = new Border();
        var pending = new Border();
        viewport.Prepare(visible);
        viewport.Content = visible;
        viewport.Prepare(pending);

        viewport.Release(pending);
        Assert.IsNull(pending.Parent);
        viewport.Release(visible);
        Assert.AreSame(viewport, visible.Parent);
        Assert.AreSame(visible, viewport.GetVisualChildren().Single());

        viewport.Content = new Border();
        Assert.IsNull(visible.Parent);
        Assert.IsNull(visible.GetVisualParent());
    }

    [TestMethod]
    public void ReturningToACachedPageRestoresOnlyItsVisualParent()
    {
        var viewport = new PageViewport();
        var cached = new Border();
        viewport.Prepare(cached);
        viewport.Content = cached;
        var temporary = new Border();
        viewport.Content = temporary;

        Assert.AreSame(viewport, cached.Parent);
        Assert.IsNull(cached.GetVisualParent());
        Assert.AreSame(temporary, viewport.GetVisualChildren().Single());

        viewport.Prepare(cached);
        viewport.Content = cached;
        Assert.AreSame(cached, viewport.GetVisualChildren().Single());
        Assert.AreSame(viewport, cached.Parent);
        Assert.IsNull(temporary.Parent);
    }
}