using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;

namespace PCL.Test;

[TestClass]
public class LocalizationTest
{
    [TestMethod]
    public void LanguageFontProfilesShouldMatchGlyphStandard()
    {
        Assert.AreEqual(LocalizationFontProfile.SimplifiedChinese, ProfileOf("zh-CN"));
        Assert.AreEqual(LocalizationFontProfile.TraditionalChinese, ProfileOf("zh-TW"));
        Assert.AreEqual(LocalizationFontProfile.Japanese, ProfileOf("ja-JP"));
        Assert.AreEqual(LocalizationFontProfile.English, ProfileOf("en-US"));
        Assert.AreEqual(LocalizationFontProfile.English, ProfileOf("en-GB"));
        Assert.AreEqual(LocalizationFontProfile.Other, ProfileOf("fr-FR"));
        Assert.AreEqual(LocalizationFontProfile.Other, ProfileOf("es-ES"));
        return;

        static LocalizationFontProfile ProfileOf(string code)
        {
            return LocalizationService.SupportedLanguages.Single(language => language.Code == code)
                .FontProfile;
        }
    }

    [TestMethod]
    public void FontProfileAliasesShouldNotMakeLanguageResourceSupported()
    {
        Assert.IsFalse(LocalizationService.IsLanguageSupported("zh-HK"));
        Assert.AreEqual(
            LocalizationService.DefaultLanguageCode,
            LocalizationService.ResolveLanguage("zh-HK").Code);
    }
}