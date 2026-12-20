using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class JijVersionSemanticsTest
{
    [TestMethod]
    [DataRow("1.2.3", ">=1.0 <2", JijVersionMatch.Satisfied)]
    [DataRow("2.0", ">=1.0 <2", JijVersionMatch.Unsatisfied)]
    [DataRow("1.2.3", "1.2.x", JijVersionMatch.Satisfied)]
    [DataRow("1.3", "1.2.*", JijVersionMatch.Unsatisfied)]
    [DataRow("1.2", "1.X", JijVersionMatch.Satisfied)]
    [DataRow("1.9", "~1", JijVersionMatch.Satisfied)]
    [DataRow("1.3", "~1.2", JijVersionMatch.Unsatisfied)]
    [DataRow("1.2.9", "~1.2.3", JijVersionMatch.Satisfied)]
    [DataRow("1.9", "^1.2.3", JijVersionMatch.Satisfied)]
    [DataRow("2", "^1.2.3", JijVersionMatch.Unsatisfied)]
    [DataRow("0.2.9", "^0.2.3", JijVersionMatch.Satisfied)]
    [DataRow("0.3", "^0.2.3", JijVersionMatch.Unsatisfied)]
    [DataRow("0.0.4", "^0.0.3", JijVersionMatch.Unsatisfied)]
    [DataRow("0.5", "^0", JijVersionMatch.Satisfied)]
    [DataRow("1.2.3+build.1", "=1.2.3+other", JijVersionMatch.Satisfied)]
    [DataRow("1.2.3-beta.2", "<1.2.3", JijVersionMatch.Satisfied)]
    [DataRow("1.2.3-beta.10", ">1.2.3-beta.2", JijVersionMatch.Satisfied)]
    [DataRow("1.2.3-alpha", "<1.2.3-beta", JijVersionMatch.Satisfied)]
    [DataRow("1.2.3-1", "<1.2.3-alpha", JijVersionMatch.Satisfied)]
    [DataRow("1.2.3-alpha.1", ">1.2.3-alpha", JijVersionMatch.Satisfied)]
    [DataRow("3", "1 || >=3", JijVersionMatch.Satisfied)]
    [DataRow("2", "1 || >=3", JijVersionMatch.Unsatisfied)]
    [DataRow("2", "invalid || >=2", JijVersionMatch.Satisfied)]
    [DataRow("1", "invalid || >=2", JijVersionMatch.Unknown)]
    [DataRow("1", ">2 invalid", JijVersionMatch.Unknown)]
    [DataRow("1", "", JijVersionMatch.Satisfied)]
    [DataRow("1", null, JijVersionMatch.Satisfied)]
    [DataRow("unknown", "*", JijVersionMatch.Unknown)]
    [DataRow("${version}", ">=1", JijVersionMatch.Unknown)]
    [DataRow(null, "*", JijVersionMatch.Unknown)]
    [DataRow("1", "1 ||", JijVersionMatch.Satisfied)]
    [DataRow("1", ">=", JijVersionMatch.Unknown)]
    [DataRow("1", "1.x.2", JijVersionMatch.Unknown)]
    [DataRow("1", ">1.x", JijVersionMatch.Unknown)]
    [DataRow("1", "1 - 2", JijVersionMatch.Unknown)]
    [DataRow("999999999999999999999", ">999999999999999999998", JijVersionMatch.Satisfied)]
    public void EvaluatesFabric(string? version, string? range, JijVersionMatch expected)
    {
        Assert.AreEqual(expected, JijVersionSemantics.Evaluate(version, range, ModLoader.Fabric));
    }

    [TestMethod]
    [DataRow("1", "[1,2)", JijVersionMatch.Satisfied)]
    [DataRow("2", "[1,2)", JijVersionMatch.Unsatisfied)]
    [DataRow("2", "(1,2]", JijVersionMatch.Satisfied)]
    [DataRow("1", "(1,2]", JijVersionMatch.Unsatisfied)]
    [DataRow("1.2", "[1.2]", JijVersionMatch.Satisfied)]
    [DataRow("1.3", "[1.2]", JijVersionMatch.Unsatisfied)]
    [DataRow("0.9", "(,1.0]", JijVersionMatch.Satisfied)]
    [DataRow("9", "[1.0,)", JijVersionMatch.Satisfied)]
    [DataRow("1", "(,1),[2,)", JijVersionMatch.Unsatisfied)]
    [DataRow("2", "(,1), [2,)", JijVersionMatch.Satisfied)]
    [DataRow("1.5", "[1,2],[3,4]", JijVersionMatch.Satisfied)]
    [DataRow("1", "[1,1]", JijVersionMatch.Satisfied)]
    [DataRow("1", "(1,1)", JijVersionMatch.Unsatisfied)]
    [DataRow("1", "[2,1]", JijVersionMatch.Unknown)]
    [DataRow("1", "[1,2", JijVersionMatch.Unknown)]
    [DataRow("1", "[bad,2]", JijVersionMatch.Unknown)]
    [DataRow("1", "[,2]", JijVersionMatch.Unknown)]
    [DataRow("1", "[1,2],", JijVersionMatch.Unknown)]
    [DataRow("1", "[1,2]garbage", JijVersionMatch.Unknown)]
    [DataRow("1", "1", JijVersionMatch.Satisfied)]
    [DataRow("2", "1", JijVersionMatch.Satisfied)]
    [DataRow("1.0-alpha", "[1.0-alpha,1.0-beta)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-beta", "[1.0-alpha,1.0-beta)", JijVersionMatch.Unsatisfied)]
    [DataRow("1.0-milestone", "[1.0-beta,1.0-rc)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-rc", "[1.0-milestone,1.0-snapshot)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-SNAPSHOT", "[1.0-rc,1.0)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-sp", "(1.0,1.1)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-sp", "(,1.0]", JijVersionMatch.Unsatisfied)]
    [DataRow("1.0-foo", "(1.0-sp,)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-GA", "[1.0]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-final", "[1.0]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-release", "[1.0]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-cr1", "[1.0-rc1]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-a1", "[1.0-alpha1]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-b2", "[1.0-beta2]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-m3", "[1.0-milestone3]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-rc10", "(1.0-rc2,1.0)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-rc2", "[1.0-rc10,1.0)", JijVersionMatch.Unsatisfied)]
    [DataRow("1.0-rc.10", "(1.0-rc.2,1.0)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-1", "(1.0,)", JijVersionMatch.Satisfied)]
    [DataRow("1.0.1", "(1.0-1,)", JijVersionMatch.Satisfied)]
    [DataRow("1.0.0", "[1]", JijVersionMatch.Satisfied)]
    [DataRow("1.0.0-final", "[1]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-alpha01", "[1.0-alpha1]", JijVersionMatch.Satisfied)]
    [DataRow("1.0-rc999999999999999999999", "(1.0-rc999999999999999999998,1.0)", JijVersionMatch.Satisfied)]
    [DataRow("1.0-sp", "[1.0-sp,1.0-rc]", JijVersionMatch.Unknown)]
    [DataRow("${version}", "[1,2)", JijVersionMatch.Unknown)]
    [DataRow("unknown", "[1,2)", JijVersionMatch.Unknown)]
    [DataRow("1", "${version}", JijVersionMatch.Unknown)]
    [DataRow("1", ">=1", JijVersionMatch.Unknown)]
    [DataRow("1", "[1,${version}]", JijVersionMatch.Unknown)]
    public void EvaluatesMaven(string version, string range, JijVersionMatch expected)
    {
        Assert.AreEqual(expected, JijVersionSemantics.Evaluate(version, range, ModLoader.Forge));
        Assert.AreEqual(expected, JijVersionSemantics.Evaluate(version, range, ModLoader.NeoForge));
    }

    [TestMethod]
    public void SupportsQuiltLegacyFabricAndNeoForge()
    {
        Assert.AreEqual(JijVersionMatch.Satisfied, JijVersionSemantics.Evaluate("1.2", "1.x", ModLoader.Quilt));
        Assert.AreEqual(JijVersionMatch.Satisfied, JijVersionSemantics.Evaluate("1.2", "1.x", ModLoader.LegacyFabric));
        Assert.AreEqual(JijVersionMatch.Satisfied, JijVersionSemantics.Evaluate("1.2", "[1,2)", ModLoader.NeoForge));
    }
}
