using System.Threading.Tasks;
using Avalonia;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;
using PCL.Views.Pages.Instance;

namespace PCL.Test.UI;

[TestClass]
[DoNotParallelize]
public sealed class MyListItemTest
{
    [TestMethod]
    [DataRow("Fabric 1.21", "Fabric 1.21")]
    [DataRow("First\r\nSecond", "First Second")]
    [DataRow("First\nSecond", "First Second")]
    [DataRow("First\rSecond", "First Second")]
    [DataRow("First \n Second", "First Second")]
    [DataRow("First\r\n\r\nSecond", "First Second")]
    [DataRow("一起探索\n方块世界", "一起探索 方块世界")]
    [DataRow("\r\n", "")]
    [DataRow("First\u0085Second", "First Second")]
    [DataRow("First\u2028Second", "First Second")]
    [DataRow("First\u2029Second", "First Second")]
    [DataRow("First\v\fSecond", "First Second")]
    public Task InstanceDescriptionUsesSingleLineText(string description, string expected)
    {
        return UiTest.RunAsync(() =>
        {
            var item = new MyListItem { Info = "Previous" };
            InstanceVersionItem.BindDescription(item, () => description);

            Assert.AreEqual(expected, item.Info);
            Assert.AreEqual(expected, item.LabInfo.Text);
            Assert.AreEqual(expected.Length > 0, item.LabInfo.IsVisible);
        });
    }

    [TestMethod]
    public Task OtherBoundInfoPreservesLineBreaks()
    {
        return UiTest.RunAsync(() =>
        {
            var item = new MyListItem();
            const string text = "First\nSecond";
            LocalizedText.Bind(item, MyListItem.InfoProperty, () => text);
            Assert.AreEqual(text, item.LabInfo.Text);
        });
    }

    [TestMethod]
    [DataRow("First\nSecond")]
    [DataRow("First\u2028Second")]
    [DataRow("First\u2029Second")]
    public Task BoundLineBreakDoesNotStretchInstanceLogo(string description)
    {
        return UiTest.RunAsync(() =>
        {
            static Size MeasureLogo(string text)
            {
                var item = new MyListItem
                {
                    Title = "Instance",
                    Height = 42,
                    Type = MyListItem.CheckType.Clickable,
                    Logo = "avares://PCL.Launcher/Assets/Images/Blocks/Grass.png"
                };
                InstanceVersionItem.BindDescription(item, () => text);
                var size = new Size(600, item.Height);
                item.Measure(size);
                item.Arrange(new Rect(size));

                Assert.IsNotNull(item.pathLogo);
                return item.pathLogo.Bounds.Size;
            }

            var singleLine = MeasureLogo("First Second");
            var twoLines = MeasureLogo(description);
            Assert.IsTrue(singleLine.Height > 0);
            Assert.AreEqual(singleLine, twoLines);
        });
    }
}
