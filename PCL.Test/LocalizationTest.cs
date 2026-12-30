using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;
using PCL.Core.UI;

namespace PCL.Test;

[TestClass]
public class LocalizationTest
{
    [TestMethod]
    public async Task DictionaryPreservesEscapesWhitespaceAndEmptyTranslations()
    {
        await Dispatcher.UIThread.InvokeAsync(VerifyDictionary);
    }

    private static void VerifyDictionary()
    {
        using var text = new StringReader(
            /* language=AXAML */
            """
            <ResourceDictionary xmlns="https://github.com/avaloniaui"
                                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                                xmlns:s="clr-namespace:System;assembly=System.Runtime"
                                xml:space="preserve">
                <s:String x:Key="test"> A &amp; B&#xA;{0} </s:String><s:String x:Key="empty" />
            </ResourceDictionary>
            """);
        using var reader = XmlReader.Create(text);

        var resources = LocalizationBackend.ReadDictionary(reader);

        Assert.AreEqual(" A & B\n{0} ", resources["test"]);
        Assert.AreEqual("", resources["empty"]);
    }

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
    [DataRow("de-DE", new[] { "de-DE", "en-US", "zh-CN" })]
    [DataRow("en-GB", new[] { "en-GB", "en-US", "zh-CN" })]
    [DataRow("en-US", new[] { "en-US", "zh-CN" })]
    [DataRow("zh-TW", new[] { "zh-TW", "zh-CN" })]
    [DataRow("zh-MEME", new[] { "zh-MEME", "zh-CN" })]
    [DataRow("lzh", new[] { "lzh", "zh-CN" })]
    [DataRow("zh-CN", new[] { "zh-CN" })]
    [DataRow(null, new[] { "zh-CN" })]
    public void ResourceLookupPrioritizesLocalTranslations(string? languageCode, string[] expected)
    {
        var order = LocalizationService.GetResourceLookupOrder(languageCode);
        Assert.AreSequenceEqual(expected, [.. order]);
    }

    [TestMethod]
    public void UnsupportedLanguagesOutsideChineseFallBackToEnglish()
    {
        Assert.AreEqual("en-US", LocalizationService.ResolveLanguage("qaa-AA").Code);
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