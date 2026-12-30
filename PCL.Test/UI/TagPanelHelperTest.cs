using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;
using PCL.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class TagPanelHelperTest
{
    [TestMethod]
    public async Task UnattachedPanelShowsDistinctTagsInDisplayOrder()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var panel = new StackPanel();
            const string first = "Common.Action.Confirm";
            const string second = "Common.Action.Back";
            TagPanelHelper.FillLocalized(panel, [first, " ", second, first]);

            var labels = panel.Children.Cast<Border>().Select(tag => ((TextBlock)tag.Child!).Text);
            var expected = new[]
            {
                Lang.Text(first),
                Lang.Text(second)
            }.Order(StringComparer.CurrentCulture);
            CollectionAssert.AreEqual(expected.ToArray(), labels.ToArray());
            Assert.IsTrue(panel.IsVisible);

            TagPanelHelper.FillLocalized(panel, []);
            Assert.IsFalse(panel.IsVisible);
            Assert.IsEmpty(panel.Children);
        });
    }
}