using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Java.Scanner;

namespace PCL.Core.Test.Minecraft;

[TestClass]
public sealed class ManagedRuntimeScannerTest
{
    [TestMethod]
    [DataRow("21/bin/java")]
    [DataRow("21/jre.bundle/Contents/Home/bin/java")]
    [DataRow("21/bin/java.exe")]
    public void RescanFindsNewlyInstalledRuntime(string relativePath)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.GetFullPath(relativePath, root.FullName);
            var scanner = new ManagedRuntimeScanner(root.FullName, Path.GetFileName(path));
            var results = new List<string>();
            scanner.Scan(results);
            Assert.IsEmpty(results);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1]);
            scanner.Scan(results);
            Assert.AreSequenceEqual([path], results);
        }
        finally
        {
            root.Delete(true);
        }
    }
}