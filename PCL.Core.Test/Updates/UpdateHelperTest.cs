using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Essentials;

namespace PCL.Core.Test.Updates;

[TestClass]
public sealed class UpdateHelperTest
{
    [TestMethod]
    public void ReplaceKeepsBackupAfterSuccess()
    {
        var root = CreateRoot();
        var source = Path.Combine(root, "source");
        var target = Path.Combine(root, "target");
        try
        {
            File.WriteAllText(source, "new-longer");
            File.WriteAllText(target, "old");

            var error = UpdateHelper.Replace(source, target);

            Assert.IsNull(error);
            Assert.AreEqual("new-longer", File.ReadAllText(target));
            Assert.AreEqual(
                1,
                Directory.GetFiles(root, "target.bak.*").Length);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void ReplaceDoesNotTouchTargetWhenSourceHashIsRejected()
    {
        var root = CreateRoot();
        var source = Path.Combine(root, "source");
        var target = Path.Combine(root, "target");
        try
        {
            File.WriteAllText(source, "new-longer");
            File.WriteAllText(target, "old");

            var error = UpdateHelper.Replace(
                source,
                target,
                "0000000000000000000000000000000000000000000000000000000000000000");

            Assert.IsNotNull(error);
            Assert.AreEqual("old", File.ReadAllText(target));
            Assert.AreEqual(0, Directory.GetFiles(root, "target.bak.*").Length);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"pcl-update-helper-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}