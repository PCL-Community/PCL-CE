using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;
using PCL.Core.Platform;
using PCL.Platform;

namespace PCL.Core.Test;

[TestClass]
public sealed class LaunchFontsTest
{
    [TestMethod]
    public void WindowsFallbackShouldRespectUiLanguage()
    {
        using var services = new ServiceCollection()
            .AddPlatformServices(PlatformKind.Windows)
            .BuildServiceProvider();
        var provider = services.GetRequiredService<IPlatformFontProvider>();

        Assert.AreEqual("Segoe UI", First(LocalizationFontProfile.English));
        Assert.AreEqual("Microsoft YaHei UI", First(LocalizationFontProfile.SimplifiedChinese));
        Assert.AreEqual("Microsoft JhengHei UI", First(LocalizationFontProfile.TraditionalChinese));
        Assert.AreEqual("Yu Gothic UI", First(LocalizationFontProfile.Japanese));
        Assert.AreEqual("Malgun Gothic", First(LocalizationFontProfile.Korean));
        return;

        string First(LocalizationFontProfile profile)
        {
            return provider.GetFallbackFamilies(profile)[0];
        }
    }

    [TestMethod]
    [DataRow("HarmonyOS Sans SC")]
    [DataRow("Microsoft YaHei UI")]
    [DataRow("微软雅黑")]
    public void DesktopFontShouldNotOverrideDifferentRegionalGlyphs(string desktop)
    {
        var simplified = LinuxFontProvider.GetFallbackFamilies(
            LocalizationFontProfile.SimplifiedChinese,
            desktop);
        var japanese = LinuxFontProvider.GetFallbackFamilies(
            LocalizationFontProfile.Japanese,
            desktop);

        Assert.AreEqual(desktop, simplified[0]);
        Assert.Contains(desktop, japanese.SkipWhile(font => font != "Noto Sans CJK JP"));
    }

    [TestMethod]
    public void LinuxShouldOnlyPreferYaHeiWhenTheDesktopRequestsIt()
    {
        const string yaHei = "Microsoft YaHei UI";
        foreach (var profile in Enum.GetValues<LocalizationFontProfile>())
        {
            var defaults = LinuxFontProvider.GetFallbackFamilies(profile, null);
            Assert.DoesNotContain(yaHei, defaults);
            Assert.DoesNotContain("Segoe UI", defaults);
            Assert.DoesNotContain("PingFang SC", defaults);
        }

        var selected = LinuxFontProvider.GetFallbackFamilies(
            LocalizationFontProfile.SimplifiedChinese,
            yaHei);
        Assert.AreEqual(yaHei, selected[0]);
    }

    [TestMethod]
    public void MacOsShouldPreferRegionalFamiliesAndSanFranciscoBeforeHelvetica()
    {
        using var services = new ServiceCollection()
            .AddPlatformServices(PlatformKind.MacOs)
            .BuildServiceProvider();
        var provider = services.GetRequiredService<IPlatformFontProvider>();
        var english = provider.GetFallbackFamilies(LocalizationFontProfile.English);
        Assert.Contains("SF Pro", english.TakeWhile(font => font != "Helvetica Neue"));
        Assert.DoesNotContain("Segoe UI", english);
        Assert.AreEqual(
            "PingFang SC",
            provider.GetFallbackFamilies(LocalizationFontProfile.SimplifiedChinese)[0]);
        Assert.AreEqual(
            "Hiragino Sans",
            provider.GetFallbackFamilies(LocalizationFontProfile.Japanese)[0]);
    }

    [TestMethod]
    public void PlasmaShouldUseGeneralFontInsteadOfWindowTitleOrFixedFont()
    {
        var family = LinuxFontProvider.ParsePlasmaFont(
        [
            "[WM]",
            "font=Title,11",
            "[General]",
            "fixed=Monospace,11",
            "font=HarmonyOS Sans SC,10,-1,5,500,0,0,0,0,0,0,0,0,0,0,1,Medium"
        ]);
        Assert.AreEqual("HarmonyOS Sans SC", family);
    }

    [TestMethod]
    [DataRow("'Google Sans Medium 10.5'", "Google Sans")]
    [DataRow("'Noto Sans CJK SC 11'", "Noto Sans CJK SC")]
    [DataRow("'Source Sans 3 12px'", "Source Sans 3")]
    public void GnomeFontShouldKeepFamilyWithoutStyleOrSize(string setting, string expected)
    {
        Assert.AreEqual(expected, LinuxFontProvider.ParseGnomeFont(setting));
    }
}