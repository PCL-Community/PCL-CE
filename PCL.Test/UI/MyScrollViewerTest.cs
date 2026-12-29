using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class MyScrollViewerTest
{
    [TestMethod]
    public async Task ScrollDeltaUsesLatestOffsetBeforeNextLayout()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var viewer = new MyScrollViewer();
            typeof(ScrollViewer).GetProperty(nameof(ScrollViewer.Extent))!
                .SetValue(viewer, new Size(200, 600));
            typeof(ScrollViewer).GetProperty(nameof(ScrollViewer.Viewport))!
                .SetValue(viewer, new Size(100, 200));

            viewer.Offset = new Vector(30, 400);
            viewer.PerformVerticalOffsetDelta(-120);
            Assert.AreEqual(new Vector(30, 280), viewer.Offset);

            viewer.ScrollToHome();
            viewer.PerformVerticalOffsetDelta(120);
            Assert.AreEqual(new Vector(0, 120), viewer.Offset);
        });
    }

    [TestMethod]
    public async Task SnapSettingsFollowChangesBeforeAndAfterTemplateApplication()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var presenter = new ScrollContentPresenter();
            var viewer = new MyScrollViewer
            {
                HorizontalSnapPointsType = SnapPointsType.Mandatory,
                VerticalSnapPointsAlignment = SnapPointsAlignment.Center,
                Template = new FuncControlTemplate<MyScrollViewer>((_, scope) =>
                {
                    scope.Register("PART_ScrollContentPresenter", presenter);
                    return presenter;
                })
            };

            viewer.ApplyTemplate();
            Assert.AreEqual(SnapPointsType.Mandatory, presenter.HorizontalSnapPointsType);
            Assert.AreEqual(SnapPointsAlignment.Center, presenter.VerticalSnapPointsAlignment);

            viewer.HorizontalSnapPointsAlignment = SnapPointsAlignment.Far;
            viewer.VerticalSnapPointsType = SnapPointsType.Mandatory;
            viewer.ClearValue(ScrollViewer.HorizontalSnapPointsTypeProperty);
            Assert.AreEqual(SnapPointsAlignment.Far, presenter.HorizontalSnapPointsAlignment);
            Assert.AreEqual(SnapPointsType.Mandatory, presenter.VerticalSnapPointsType);
            Assert.AreEqual(SnapPointsType.None, presenter.HorizontalSnapPointsType);
        });
    }
}