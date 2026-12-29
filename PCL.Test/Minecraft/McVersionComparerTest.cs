using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class McVersionComparerTest
{
    [TestMethod]
    [DataRow("1.9", "1.10", -1)]
    [DataRow("1.20.10", "1.20.2", 1)]
    [DataRow("1.21", "1.21.0", -1)]
    [DataRow("1.21.1", "1.21.1", 0)]
    [DataRow("26.1", "1.21.11", 1)]
    [DataRow("26.1-snapshot-1", "26.1", -1)]
    [DataRow("1.21-pre2", "1.21-rc1", -1)]
    [DataRow("1.01", "1.1", -1)]
    public void OrdersNumericVersionsAndPrereleases(string left, string right, int expected)
    {
        Assert.AreEqual(expected, McVersionComparer.CompareVersion(left, right));
        Assert.AreEqual(-expected, McVersionComparer.CompareVersion(right, left));
    }

    [TestMethod]
    [DataRow("1.20.6", true)]
    [DataRow("1.", false)]
    [DataRow("25.0", false)]
    [DataRow("25.1", true)]
    [DataRow("26.1-snapshot-1", true)]
    [DataRow("26w14a", false)]
    public void RecognizesVanillaPrefixes(string name, bool expected)
    {
        Assert.AreEqual(expected, McInstanceInfo.IsFormatFit(name));
    }
}