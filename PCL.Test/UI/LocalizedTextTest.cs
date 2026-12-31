using System.Threading.Tasks;
using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test.UI;

[TestClass]
[DoNotParallelize]
public sealed class LocalizedTextTest
{
    [TestMethod]
    public Task UpdatingTextUsesTheNewFactoryOnceAndRestoresAnOverwrittenBinding()
    {
        return UiTest.RunAsync(VerifyRebinding);
    }

    private static void VerifyRebinding()
    {
        var label = new TextBlock();
        LocalizedText.Bind(label, TextBlock.TextProperty, () => "initial");

        var evaluations = 0;
        LocalizedText.Bind(label, TextBlock.TextProperty, () => $"update {++evaluations}");
        Assert.AreEqual("update 1", label.Text);

        label.Text = "temporary";
        LocalizedText.Bind(label, TextBlock.TextProperty, () => "restored");
        Assert.AreEqual("restored", label.Text);
    }
}