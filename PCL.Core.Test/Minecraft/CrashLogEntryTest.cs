using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Minecraft;

[TestClass]
public class CrashLogEntryTest
{
    [TestMethod]
    [DataRow("Error: Could not find or load main class qa.MissingMain", "MissingMainClass")]
    [DataRow("错误: 找不到或无法加载主类 qa.MissingMain", "MissingMainClass")]
    [DataRow("Caused by: java.lang.ClassNotFoundException: qa.MissingMain", "MissingJavaClass")]
    public void CurrentFailureExcludesPreviousLaunch(string output, string expected)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var instance = Path.Combine(root, "versions", "game");
            var logs = Directory.CreateDirectory(Path.Combine(instance, "logs"));
            var oldLog = Path.Combine(logs.FullName, "latest.log");
            File.WriteAllText(oldLog, "java.lang.OutOfMemoryError: Java heap space");
            File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddMinutes(-1));

            var context = new CrashAnalysisContext(1, root);
            new CrashLogCollector(context)
                {
                    CollectDebugLog = static () => false
                }
                .Collect(instance, [output], DateTime.UtcNow.AddSeconds(-5));
            Assert.IsTrue(new CrashLogPreparer(context).Prepare());
            var result = new CrashDetector().Analyze(context.PreparedLogs!, null);
            var finding = result.Findings.Single();
            Assert.AreEqual(expected, finding.Cause.ToString());
            Assert.AreEqual("qa.MissingMain", finding.Details.Single());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    [DataRow("line1\r\nline2\r\nline3")]
    [DataRow("line1\nline2\nline3")]
    [DataRow("line1\rline2\rline3")]
    [DataRow("line1\r\nline2\nline3\rline4")]
    public void TestCollectorSplitsEveryLineEnding(string content)
    {
        var root = Path.Combine(Path.GetTempPath(), "PCLTest", Path.GetRandomFileName());
        var instanceDir = Path.Combine(root, "versions", "1.20.1");
        Directory.CreateDirectory(instanceDir);
        try
        {
            File.WriteAllText(Path.Combine(instanceDir, "latest.log"), content, new UTF8Encoding(false));
            var context = new CrashAnalysisContext(0, root);
            new CrashLogCollector(context)
            {
                CollectDebugLog = static () => false
            }.Collect(instanceDir, null, DateTime.MinValue);

            var expected = content.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);
            CollectionAssert.AreEqual(expected, context.RawFiles.Single().Lines.ToArray());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}