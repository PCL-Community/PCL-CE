using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;

namespace PCL.Core.Test.UI;

[TestClass]
public sealed class FormatCultureSelectionTest
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("auto")]
    [DataRow("AUTO")]
    public void AutoSelectsSystemFormatEvenWhenIcuAcceptsItAsACulture(string? value)
    {
        Assert.AreEqual(0, PageSetupLauncherLanguageViewModel.ResolveFormatCultureIndex(value));
    }

    [TestMethod]
    public void FollowingTheUiLanguageIsDistinctFromTheSystemFormat()
    {
        Assert.AreEqual(
            1,
            PageSetupLauncherLanguageViewModel.ResolveFormatCultureIndex(
                LocalizationService.FormatCultureFollowLanguage));
    }
}