using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

namespace PCL.Core.Test.UI;

[TestClass]
public sealed class MotdTextRendererTest
{
    [TestMethod]
    public void FormattingAppliesOnlyToFollowingText()
    {
        var target = new TextBlock();
        MotdTextRenderer.Render(target, "§cRed§lBold§rPlain", true, 2, 12d);

        var runs = target.Inlines!.OfType<Run>().ToArray();
        Assert.HasCount(3, runs);
        Assert.AreEqual(FontWeight.Normal, runs[0].FontWeight);
        Assert.AreEqual(FontWeight.Bold, runs[1].FontWeight);
        Assert.AreEqual(FontWeight.Normal, runs[2].FontWeight);
        var colors = runs.Select(run => ((ISolidColorBrush)run.Foreground!).Color).ToArray();
        Assert.AreEqual(colors[0], colors[1]);
        Assert.AreNotEqual(colors[1], colors[2]);
    }

    [TestMethod]
    [DataRow("§n§m")]
    [DataRow("§m§n")]
    public void UnderlineAndStrikethroughCanCoexist(string codes)
    {
        var target = new TextBlock();
        MotdTextRenderer.Render(target, $"{codes}Both§rPlain", false, 2, 12d);

        var runs = target.Inlines!.OfType<Run>().ToArray();
        var decorations = runs[0].TextDecorations!;
        Assert.Contains(d => d.Location == TextDecorationLocation.Underline, decorations);
        Assert.Contains(d => d.Location == TextDecorationLocation.Strikethrough, decorations);
        Assert.AreNotEqual(true, runs[1].TextDecorations?.Any());
    }
}