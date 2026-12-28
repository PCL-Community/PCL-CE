using System.Threading.Tasks;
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