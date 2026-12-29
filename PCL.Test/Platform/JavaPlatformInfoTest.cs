using System;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Platform;

namespace PCL.Test.Platform;

[TestClass]
public sealed class JavaPlatformInfoTest
{
    [TestMethod]
    [SupportedOSPlatform("linux")]
    public void LinuxJavaMarksRuntimeExecutable()
    {
        if (!OperatingSystem.IsLinux()) Assert.Inconclusive("仅在 Linux 上验证 Unix 执行位");

        var path = Path.Combine(
            Path.GetTempPath(),
            $"pcl-java-mode-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllText(path, "java");
            new LinuxJavaPlatformInfo().MakeExecutable(path);

            var mode = File.GetUnixFileMode(path);
            Assert.IsTrue(mode.HasFlag(UnixFileMode.UserExecute));
            Assert.IsTrue(mode.HasFlag(UnixFileMode.GroupExecute));
            Assert.IsTrue(mode.HasFlag(UnixFileMode.OtherExecute));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}