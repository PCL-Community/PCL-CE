using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class JijRemovalImpactReportTest
{
    private static readonly JijTarget Target = new(ModLoader.Fabric, "1.21", "0.16");

    [TestMethod]
    public void ReadOnlyApiAndFormatterSeparateConfirmedAndUnknown()
    {
        var provider = Root("provider.jar", "library");
        var consumer = Root("consumer.jar", "consumer", "library");
        var report = JijRemovalImpactAnalysis.Analyze([provider, consumer], [provider], Target);
        var text = PageInstanceCompResourceViewModel.FormatRemovalImpactReport(report, [], Target, Text);

        StringAssert.Contains(text, "Impact.ReadOnly");
        StringAssert.Contains(text, "Impact.Target:1.21|Fabric|0.16");
        StringAssert.Contains(text, "Impact.Affected" + Environment.NewLine + "Impact.Dependency:consumer.jar|consumer|library|*");
        StringAssert.Contains(text, "Impact.Unknown" + Environment.NewLine + "Impact.None");
        Assert.IsTrue(provider.Enabled);
        Assert.IsTrue(consumer.Enabled);
        Assert.AreSame(consumer, report.AffectedRoots.Single());
    }

    [TestMethod]
    public void IncompleteOrPendingInputNeverAppearsAsConfirmedImpact()
    {
        var provider = Root("provider.jar", "library");
        var consumer = Root("consumer.jar", "consumer", "library");
        var report = JijRemovalImpactAnalysis.Analyze([provider, consumer], [provider], Target);
        var text = PageInstanceCompResourceViewModel.FormatRemovalImpactReport(report,
            ["pending.jar", "shallow.jar"], Target, Text);

        StringAssert.Contains(text, "Impact.Affected" + Environment.NewLine + "Impact.None");
        StringAssert.Contains(text, "Impact.Unknown" + Environment.NewLine + "Impact.Dependency:consumer.jar|consumer|library|*");
        StringAssert.Contains(text, "Impact.Incomplete:pending.jar");
        StringAssert.Contains(text, "Impact.Incomplete:shallow.jar");
    }

    [TestMethod]
    public void TargetUsesActualInstanceAndDoesNotGuessMixedOrUnknownLoaders()
    {
        var target = PageInstanceCompResourceViewModel.CreateRemovalImpactTarget(new McInstanceInfo
        {
            HasQuilt = true, Quilt = "0.27", VanillaName = "1.21"
        });
        Assert.AreEqual(new JijTarget(ModLoader.Quilt, "1.21", "0.27"), target);
        target = PageInstanceCompResourceViewModel.CreateRemovalImpactTarget(new McInstanceInfo
        {
            HasFabric = true, HasForge = true, Reliable = false, VanillaName = "guessed"
        });
        Assert.IsNull(target.Loader);
        Assert.IsNull(target.MinecraftVersion);
        Assert.AreEqual(new JijTarget(), PageInstanceCompResourceViewModel.CreateRemovalImpactTarget(null));
    }

    [TestMethod]
    public void UnknownTargetMovesOtherwiseConfirmedImpactToUnknown()
    {
        var provider = Root("provider.jar", "library");
        var consumer = Root("consumer.jar", "consumer", "library");
        var report = JijRemovalImpactAnalysis.Analyze([provider, consumer], [provider], Target);
        var text = PageInstanceCompResourceViewModel.FormatRemovalImpactReport(report, [], new JijTarget(), Text);
        StringAssert.Contains(text, "Impact.Affected" + Environment.NewLine + "Impact.None");
        StringAssert.Contains(text, "Impact.Unknown" + Environment.NewLine + "Impact.Dependency:consumer.jar|consumer|library|*");
    }

    private static string Text(string key, object[] args) => key.Replace("Instance.Resource.", string.Empty)
        + (args.Length == 0 ? string.Empty : ":" + string.Join("|", args));

    private static JijInstanceRoot Root(string file, string id, string? dependency = null)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        using (var stream = archive.CreateEntry("fabric.mod.json").Open())
        {
            var depends = dependency is null ? "" : ",\"depends\":{\"" + dependency + "\":\"*\"}";
            stream.Write(Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"id\":\"" + id
                + "\",\"version\":\"1\"" + depends + "}"));
        }
        buffer.Position = 0;
        return new JijInstanceRoot(JarParser.Default.Parse(buffer, file));
    }
}
