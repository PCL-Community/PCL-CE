using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class TouchScrollContentPresenterTest
{
    [TestMethod]
    public async Task GestureFollowsScrollBoundsAndOptionsWhenViewportChanges()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var presenter = new TouchScrollContentPresenter
            {
                CanHorizontallyScroll = true,
                CanVerticallyScroll = true,
                Content = new Border
                {
                    Width = 400,
                    Height = 500
                }
            };
            presenter.UpdateChild();
            var gesture = presenter.GestureRecognizers.OfType<ScrollGestureRecognizer>().Single();

            presenter.Measure(new Size(100, 200));
            presenter.Arrange(new Rect(0, 0, 100, 200));
            presenter.Offset = new Vector(250, 280);
            Assert.AreEqual(new Size(400, 500), gesture.Extent);
            Assert.AreEqual(new Size(100, 200), gesture.Viewport);
            Assert.AreEqual(new Vector(250, 280), gesture.Offset);
            Assert.IsTrue(gesture.CanHorizontallyScroll);
            Assert.IsTrue(gesture.CanVerticallyScroll);

            presenter.Measure(new Size(300, 400));
            presenter.Arrange(new Rect(0, 0, 300, 400));
            Assert.AreEqual(new Size(300, 400), gesture.Viewport);
            Assert.AreEqual(new Vector(100, 100), gesture.Offset);

            presenter.CanVerticallyScroll = false;
            ScrollViewer.SetIsScrollInertiaEnabled(presenter, false);
            Assert.IsFalse(gesture.CanVerticallyScroll);
            Assert.IsTrue(gesture.CanHorizontallyScroll);
            Assert.IsFalse(gesture.IsScrollInertiaEnabled);
        });
    }
}