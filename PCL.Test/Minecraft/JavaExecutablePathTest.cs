using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Java;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class JavaExecutablePathTest
{
    [TestMethod]
    public void PosixAliasesShareOnePathAndSeparateInstallationsStayDistinct()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var first = folder.CreateSubdirectory("jdk1/bin");
            var second = folder.CreateSubdirectory("jdk2/bin");
            var java = Path.Combine(first.FullName, "java");
            var other = Path.Combine(second.FullName, "java");
            File.WriteAllText(java, "");
            File.WriteAllText(other, "");
            var directoryLink = Path.Combine(folder.FullName, "current");
            Directory.CreateSymbolicLink(directoryLink, "jdk1");
            var executableLink = Path.Combine(folder.FullName, "java");
            File.CreateSymbolicLink(executableLink, "current/bin/java");

            var path = JavaManager.GetPosixExecutablePath(java);
            Assert.AreEqual(
                path,
                JavaManager.GetPosixExecutablePath(Path.Combine(directoryLink, "bin", "java")));
            Assert.AreEqual(path, JavaManager.GetPosixExecutablePath(executableLink));
            Assert.AreNotEqual(path, JavaManager.GetPosixExecutablePath(other));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}