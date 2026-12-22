using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Watcher;
using PCL.Core.UI.Game.Log;

namespace PCL.Test.Minecraft.Watcher;

[TestClass]
public sealed class GameLogViewModelTest
{
    [TestMethod]
    public void BatchedLogKeepsNewestEntriesAcrossLimitChanges()
    {
        var buffer = new GameLogBuffer();
        var entries = Enumerable
            .Range(1, 8)
            .Select(i => new GameLogEntry($"line {i}", GameLogLevel.Info))
            .ToArray();
        buffer.Append(entries[..3], 4);
        buffer.Append(entries[3..5], 4);
        Assert.AreSequenceEqual(entries[1..5], [.. buffer.Lines]);

        buffer.Append(entries[5..], 2);
        Assert.AreSequenceEqual(entries[6..], [.. buffer.Lines]);
        buffer.Append(entries, ulong.MaxValue);
        Assert.AreSequenceEqual(
            [.. entries[6..], .. entries],
            [.. buffer.Lines]);

        buffer.Trim(0);
        Assert.IsEmpty(buffer.Lines);
    }

    [TestMethod]
    [DataRow(0, 50UL)]
    [DataRow(1, 60UL)]
    [DataRow(5, 100UL)]
    [DataRow(6, 150UL)]
    [DataRow(13, 500UL)]
    [DataRow(14, 600UL)]
    [DataRow(28, 2000UL)]
    [DataRow(29, ulong.MaxValue)]
    public void GetMaxLogCount_ReturnsConfiguredLimit(int configured, ulong expected)
    {
        Assert.AreEqual(expected, GameLogListViewModel.GetMaxLogCount(configured));
    }

    [TestMethod]
    public void FormatMaxLogHint_FormatsConfiguredValues()
    {
        Assert.AreEqual("100", GameLogContentViewModel.FormatMaxLogHint(5));
        Assert.AreEqual("500", GameLogContentViewModel.FormatMaxLogHint(13));
        Assert.AreEqual("2000", GameLogContentViewModel.FormatMaxLogHint(28));
    }
}