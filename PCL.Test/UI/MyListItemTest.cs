using System.Threading.Tasks;
using Avalonia;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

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
    public Task DirectAndBoundInfoUseSingleLineText(string description, string expected)
    {
        return UiTest.RunAsync(() =>
        {
            var item = new MyListItem { Info = description };
            Assert.AreEqual(expected, item.Info);

            item.Info = "Previous";
            LocalizedText.Bind(item, MyListItem.InfoProperty, () => description);

            Assert.AreEqual(expected, item.Info);
            Assert.AreEqual(expected, item.LabInfo.Text);
            Assert.AreEqual(expected.Length > 0, item.LabInfo.IsVisible);
        });
    }

    [TestMethod]
    public Task BoundLineBreakDoesNotStretchInstanceLogo()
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
                LocalizedText.Bind(item, MyListItem.InfoProperty, () => text);
                var size = new Size(600, item.Height);
                item.Measure(size);
                item.Arrange(new Rect(size));

                Assert.IsNotNull(item.pathLogo);
                return item.pathLogo.Bounds.Size;
            }

            var singleLine = MeasureLogo("First Second");
            var twoLines = MeasureLogo("First\nSecond");
            Assert.IsTrue(singleLine.Height > 0);
            Assert.AreEqual(singleLine, twoLines);
        });
    }
}
