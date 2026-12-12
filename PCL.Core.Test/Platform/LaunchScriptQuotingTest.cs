using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Platform;

namespace PCL.Test.Platform;

[TestClass]
public sealed class LaunchScriptQuotingTest
{
    [TestMethod]
    public void PosixQuotesSpacesAndSingleQuotes()
    {
        var service = new PosixLaunchScriptService(".sh");
        Assert.AreEqual("-Xmx2G", service.QuoteArgument("-Xmx2G"));
        Assert.AreEqual("'hello world'", service.QuoteArgument("hello world"));
        Assert.AreEqual("'it'\\''s'", service.QuoteArgument("it's"));
    }

    [TestMethod]
    public void WindowsQuotesSpacesAndSpecialCharacters()
    {
        var service = new WindowsLaunchScriptService();
        Assert.AreEqual("-Xmx2G", service.QuoteArgument("-Xmx2G"));
        Assert.AreEqual("\"hello world\"", service.QuoteArgument("hello world"));
        Assert.AreEqual("\"a&b\"", service.QuoteArgument("a&b"));
    }
}