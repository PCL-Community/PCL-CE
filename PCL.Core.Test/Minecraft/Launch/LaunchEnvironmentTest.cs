using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class LaunchEnvironmentTest
{
    [TestMethod]
    public void NormalizesLanguageCodes()
    {
        Assert.AreEqual("zh_CN", GameOptionsFile.NormalizeLanguageCode("zh-CN", true));
        Assert.AreEqual("zh_cn", GameOptionsFile.NormalizeLanguageCode("zh-CN", false));
        Assert.AreEqual("none", GameOptionsFile.NormalizeLanguageCode("", false));
    }

    [TestMethod]
    public void RejectsLanguageForPreOneDotOne()
    {
        Assert.AreEqual(
            "none",
            GameOptionsFile.ResolveLanguage(
                "zh_cn",
                true,
                new DateTime(2010, 1, 1),
                "Beta 1.7.3"));
    }

    [TestMethod]
    public void ForcesEnglishForEarlySnapshots()
    {
        Assert.AreEqual(
            "en_US",
            GameOptionsFile.ResolveLanguage(
                "zh_cn",
                true,
                new DateTime(2013, 5, 1),
                "13w17a"));
    }
}