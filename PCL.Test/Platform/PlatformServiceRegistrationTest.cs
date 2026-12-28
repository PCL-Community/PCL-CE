using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Platform;

namespace PCL.Test.Platform;

[TestClass]
public sealed class PlatformServiceRegistrationTest
{
    [TestMethod]
    public void LinuxMinecraftRulesUseLinuxClassifiers()
    {
        var rules = new LinuxMinecraftPlatformRules();

        Assert.AreSequenceEqual(
            [
                "natives-linux",
                "linux-x86_64"
            ],
            [.. rules.GetNativeClassifierNames(Architecture.X64)]);
    }

    [TestMethod]
    public void OnlyWindowsGameWindowUsesPhysicalPixels()
    {
        Assert.IsTrue(new WindowsMinecraftPlatformRules().GameWindowUsesPhysicalPixels);
        Assert.IsFalse(new LinuxMinecraftPlatformRules().GameWindowUsesPhysicalPixels);
        Assert.IsFalse(new MacOsMinecraftPlatformRules().GameWindowUsesPhysicalPixels);
    }
}